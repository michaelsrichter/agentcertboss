using System.Net;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AgentCertBoss.Api;

public sealed class CertificateAuthority
{
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";
    private const string SubjectAlternativeNameOid = "2.5.29.17";
    private const string RsaOid = "1.2.840.113549.1.1.1";

    private readonly X509Certificate2 _caCertificate;
    private readonly string _directory;
    private readonly string _password;
    private readonly TimeProvider _timeProvider;

    public CertificateAuthority(string directory, string password, TimeProvider timeProvider)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Set CERT_CA_PASSWORD before starting the local certificate service.");
        }

        _directory = directory;
        _password = password;
        _timeProvider = timeProvider;
        Directory.CreateDirectory(directory);
        _caCertificate = LoadOrCreateCa();
    }

    public X509Certificate2 CreateClientCertificate(
        string csrBase64,
        string subject,
        CertificatePolicy policy,
        string[] requestedSan)
    {
        byte[] csrBytes;
        try
        {
            csrBytes = Convert.FromBase64String(csrBase64);
        }
        catch (FormatException)
        {
            throw new ApiException(400, "invalid_csr", "The CSR must be valid Base64-encoded PKCS#10 data.");
        }

        if (csrBytes.Length is < 64 or > 16_384)
        {
            throw new ApiException(400, "invalid_csr", "The CSR must be between 64 bytes and 16 KB.");
        }

        CertificateRequest csr;
        try
        {
            csr = CertificateRequest.LoadSigningRequest(
                csrBytes,
                HashAlgorithmName.SHA256,
                CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions);
        }
        catch (CryptographicException)
        {
            throw new ApiException(400, "invalid_csr", "The CSR signature or format is not valid.");
        }

        if (!string.Equals(csr.SubjectName.Name?.Trim(), subject.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ApiException(400, "subject_mismatch", "The subject must match the subject signed into the CSR.");
        }

        if (csr.PublicKey.Oid.Value != RsaOid)
        {
            throw new ApiException(400, "unsupported_key", "The PoC certificate authority supports RSA keys.");
        }

        var csrKeyLength = GetRsaKeyLength(csr.PublicKey.EncodedKeyValue.RawData);
        if (csrKeyLength < 2048 || csrKeyLength != policy.KeyLength)
        {
            throw new ApiException(400, "invalid_key_length", "The CSR key must be at least 2048 bits and match policy.");
        }

        if (policy.ValidityDays is < 1 or > 30)
        {
            throw new ApiException(400, "invalid_validity", "Certificate validity must be between 1 and 30 days.");
        }

        var sanExtension = csr.CertificateExtensions.FirstOrDefault(
            extension => extension.Oid?.Value == SubjectAlternativeNameOid);
        if (requestedSan.Length == 0 || sanExtension is null)
        {
            throw new ApiException(400, "san_required", "The signed CSR must include at least one subject alternative name.");
        }

        var signedSans = ReadSubjectAlternativeNames(sanExtension.RawData);
        if (!signedSans.Select(NormalizeSan).Order(StringComparer.Ordinal).SequenceEqual(
                requestedSan.Select(NormalizeSan).Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new ApiException(400, "san_mismatch", "The supplied subject alternative names must match the signed CSR.");
        }

        var issuanceRequest = new CertificateRequest(csr.SubjectName, csr.PublicKey, HashAlgorithmName.SHA256);
        issuanceRequest.CertificateExtensions.Add(sanExtension);
        issuanceRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        issuanceRequest.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
        issuanceRequest.CertificateExtensions.Add(CreateEnhancedKeyUsage(ClientAuthOid));
        issuanceRequest.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(issuanceRequest.PublicKey, false));

        var now = _timeProvider.GetUtcNow();
        var serial = RandomNumberGenerator.GetBytes(16);
        using var caKey = _caCertificate.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("The local certificate authority has no RSA private key.");
        var signatureGenerator = X509SignatureGenerator.CreateForRSA(caKey, RSASignaturePadding.Pkcs1);
        return issuanceRequest.Create(
            _caCertificate.SubjectName,
            signatureGenerator,
            now.AddMinutes(-1),
            now.AddDays(policy.ValidityDays),
            serial);
    }

    public X509Certificate2 GetServerCertificate()
    {
        var path = Path.Combine(_directory, "https-server.pfx");
        if (File.Exists(path))
        {
            var existing = X509CertificateLoader.LoadPkcs12(
                File.ReadAllBytes(path), _password,
                X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);
            if (ValidateChain(existing) && existing.HasPrivateKey &&
                existing.NotAfter.ToUniversalTime() > _timeProvider.GetUtcNow().UtcDateTime)
            {
                return existing;
            }

            existing.Dispose();
            File.Delete(path);
        }

        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));
        request.CertificateExtensions.Add(CreateEnhancedKeyUsage(ServerAuthOid));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());

        var now = _timeProvider.GetUtcNow();
        using var caKey = _caCertificate.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("The local certificate authority has no RSA private key.");
        var signatureGenerator = X509SignatureGenerator.CreateForRSA(caKey, RSASignaturePadding.Pkcs1);
        using var publicCertificate = request.Create(
            _caCertificate.SubjectName,
            signatureGenerator,
            now.AddMinutes(-1),
            now.AddDays(30),
            RandomNumberGenerator.GetBytes(16));
        using var serverCertificate = publicCertificate.CopyWithPrivateKey(key);
        SavePfx(path, serverCertificate);
        return X509CertificateLoader.LoadPkcs12(
            File.ReadAllBytes(path), _password,
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet);
    }

    public string GetCaCertificatePem() => _caCertificate.ExportCertificatePem();

    public bool ValidateServerCertificate(X509Certificate2 certificate) =>
        ValidateChain(certificate) && HasEnhancedKeyUsage(certificate, ServerAuthOid);

    public bool ValidateClientCertificate(X509Certificate2 certificate)
    {
        return ValidateChain(certificate) &&
            certificate.NotBefore.ToUniversalTime() <= _timeProvider.GetUtcNow().UtcDateTime &&
            certificate.NotAfter.ToUniversalTime() > _timeProvider.GetUtcNow().UtcDateTime &&
            HasEnhancedKeyUsage(certificate, ClientAuthOid);
    }

    private X509Certificate2 LoadOrCreateCa()
    {
        var path = Path.Combine(_directory, "mock-ca.pfx");
        if (File.Exists(path))
        {
            return X509CertificateLoader.LoadPkcs12(
                File.ReadAllBytes(path), _password,
                X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet);
        }

        using var key = RSA.Create(3072);
        var request = new CertificateRequest(
            "CN=Mock AgentCertBoss PoC Issuing CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        var now = _timeProvider.GetUtcNow();
        using var certificate = request.CreateSelfSigned(now.AddMinutes(-1), now.AddYears(5));
        SavePfx(path, certificate);
        return X509CertificateLoader.LoadPkcs12(
            File.ReadAllBytes(path), _password,
            X509KeyStorageFlags.Exportable | X509KeyStorageFlags.EphemeralKeySet);
    }

    private bool ValidateChain(X509Certificate2 certificate)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(_caCertificate);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = _timeProvider.GetUtcNow().UtcDateTime;
        return chain.Build(certificate);
    }

    private static X509EnhancedKeyUsageExtension CreateEnhancedKeyUsage(string oid)
    {
        var usages = new OidCollection();
        usages.Add(new Oid(oid));
        return new X509EnhancedKeyUsageExtension(usages, critical: false);
    }

    private static bool HasEnhancedKeyUsage(X509Certificate2 certificate, string requiredOid)
    {
        var extension = certificate.Extensions
            .OfType<X509EnhancedKeyUsageExtension>()
            .FirstOrDefault();
        return extension?.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == requiredOid) == true;
    }

    private static int GetRsaKeyLength(byte[] encodedKeyValue)
    {
        try
        {
            var reader = new AsnReader(encodedKeyValue, AsnEncodingRules.DER);
            var publicKey = reader.ReadSequence();
            var modulus = publicKey.ReadIntegerBytes().Span;
            var firstByte = modulus[0] == 0 ? modulus[1] : modulus[0];
            var leadingZeroBits = BitOperations.LeadingZeroCount((uint)firstByte) - 24;
            return (modulus.Length - (modulus[0] == 0 ? 1 : 0) - 1) * 8 + (8 - leadingZeroBits);
        }
        catch (AsnContentException)
        {
            throw new ApiException(400, "invalid_csr", "The RSA public key in the CSR is not valid.");
        }
    }

    private static string[] ReadSubjectAlternativeNames(byte[] encodedExtension)
    {
        try
        {
            var reader = new AsnReader(encodedExtension, AsnEncodingRules.DER);
            var names = reader.ReadSequence();
            var values = new List<string>();
            while (names.HasData)
            {
                var tag = names.PeekTag();
                if (tag.TagClass != TagClass.ContextSpecific || tag.TagValue is not (2 or 6))
                {
                    throw new ApiException(400, "unsupported_san", "The PoC supports DNS and URI subject alternative names.");
                }

                var value = names.ReadCharacterString(UniversalTagNumber.IA5String, tag);
                values.Add($"{(tag.TagValue == 6 ? "URI" : "DNS")}:{value}");
            }

            reader.ThrowIfNotEmpty();
            return values.ToArray();
        }
        catch (AsnContentException)
        {
            throw new ApiException(400, "invalid_san", "The subject alternative name extension is not valid.");
        }
    }

    private static string NormalizeSan(string value)
    {
        if (value.StartsWith("URI:agentid://", StringComparison.OrdinalIgnoreCase))
        {
            return value.TrimEnd('/');
        }

        return value.StartsWith("DNS:", StringComparison.OrdinalIgnoreCase)
            ? value.ToLowerInvariant()
            : value;
    }

    private void SavePfx(string path, X509Certificate2 certificate)
    {
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporaryPath, certificate.Export(X509ContentType.Pkcs12, _password));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
