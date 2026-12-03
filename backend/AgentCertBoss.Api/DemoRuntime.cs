using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AgentCertBoss.Api;

public sealed record DemoCallRequest(string CertificateId, string AssetId);
public sealed record DemoCallResult(int StatusCode, string CertificateId, string ThumbprintSha256,
    string Transport, string ResponseBody);
public sealed record DemoRuntimeOptions(bool Enabled, int MtlsPort);

public sealed class DemoRuntime(
    CertificateService certificates,
    CertificateAuthority authority,
    DemoRuntimeOptions options) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, X509Certificate2> _credentials = [];
    private int _issued;

    public bool Owns(string certificateId)
    {
        lock (_credentials)
        {
            return _credentials.ContainsKey(certificateId);
        }
    }

    public async Task<string[]> CredentialIdsAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            lock (_credentials)
            {
                return _credentials.Keys.ToArray();
            }
        }
        finally { _gate.Release(); }
    }

    public async Task<CertificateRecord> IssueAsync(string? previousId, CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_issued >= 20)
            {
                throw new ApiException(429, "demo_limit", "This runtime has issued 20 demo certificates. Restart it before issuing more.");
            }
            if (previousId is not null && !Owns(previousId))
            {
                throw new ApiException(404, "demo_key_not_found", "This runtime does not hold that private key. Create a demo certificate.");
            }

            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=maintenance-demo-agent", key,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var san = new SubjectAlternativeNameBuilder();
            san.AddUri(new Uri("agentid://maintenance-demo-agent"));
            request.CertificateExtensions.Add(san.Build());
            var csr = Convert.ToBase64String(request.CreateSigningRequest());
            var record = previousId is null
                ? await certificates.EnrollAsync(new CsrEnrollmentRequest
                {
                    CsrBase64 = csr,
                    Subject = request.SubjectName.Name!,
                    San = ["URI:agentid://maintenance-demo-agent"],
                    Agent = new AgentMetadata
                    {
                        AgentName = "maintenance-demo-agent",
                        AgentIdentityId = "demo-agent-not-entra",
                        AgentIdentityBlueprintId = "demo-blueprint-not-entra",
                        Sponsor = "demo-operator"
                    }
                }, cancellationToken)
                : await certificates.RenewAsync(previousId, new CsrRenewalRequest
                {
                    CsrBase64 = csr,
                    Subject = request.SubjectName.Name!,
                    San = ["URI:agentid://maintenance-demo-agent"],
                    Reason = "key_rotation"
                }, cancellationToken);

            using var publicCertificate = X509Certificate2.CreateFromPem(record.CertificatePem);
            using var withKey = publicCertificate.CopyWithPrivateKey(key);
            // Windows Schannel needs a user-key-store import for TLS.
            var credential = X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12),
                null, OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet);
            lock (_credentials)
            {
                _credentials.Add(record.CertificateId, credential);
            }
            _issued++;
            return record;
        }
        finally { _gate.Release(); }
    }

    public async Task<DemoCallResult> CallAsync(DemoCallRequest request, CancellationToken cancellationToken)
    {
        RequireEnabled();
        if (string.IsNullOrWhiteSpace(request.AssetId) || !MaintenanceAuthorization.IsValidAssetId(request.AssetId))
        {
            throw new ApiException(400, "invalid_asset_id", "Use an asset ID such as P-103.");
        }
        await _gate.WaitAsync(cancellationToken);
        try
        {
            X509Certificate2? credential;
            lock (_credentials) { _credentials.TryGetValue(request.CertificateId ?? "", out credential); }
            if (credential is null)
            {
                throw new ApiException(404, "demo_key_not_found", "This runtime no longer holds that private key. Create a demo certificate.");
            }
            using var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                ClientCertificateOptions = ClientCertificateOption.Manual,
                ServerCertificateCustomValidationCallback = (_, server, _, errors) =>
                    server is not null &&
                    (errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) == 0 &&
                    authority.ValidateServerCertificate(server)
            };
            handler.ClientCertificates.Add(credential);
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
            try
            {
                using var response = await client.GetAsync(
                    $"https://127.0.0.1:{options.MtlsPort}/maintenance/actions-mtls?assetId={Uri.EscapeDataString(request.AssetId)}",
                    cancellationToken);
                return new DemoCallResult((int)response.StatusCode, request.CertificateId!,
                    Convert.ToHexString(SHA256.HashData(credential.RawData)), "real-mtls",
                    await response.Content.ReadAsStringAsync(cancellationToken));
            }
            catch (HttpRequestException)
            {
                throw new ApiException(502, "mtls_connection_failed", "The secure API connection failed. Check the local TLS listener and certificate trust.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ApiException(504, "mtls_timeout", "The secure API did not respond within 15 seconds. Check the server logs.");
            }
        }
        finally { _gate.Release(); }
    }

    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            foreach (var id in await GetOwnedActiveIdsAsync(cancellationToken))
            {
                await certificates.RevokeAsync(id, new RevokeCertificateRequest { Reason = "test_cleanup" }, cancellationToken);
            }
            lock (_credentials)
            {
                foreach (var credential in _credentials.Values) { credential.Dispose(); }
                _credentials.Clear();
            }
        }
        finally { _gate.Release(); }
    }

    private async Task<string[]> GetOwnedActiveIdsAsync(CancellationToken cancellationToken)
    {
        var records = await certificates.ListAsync(null, null, null, cancellationToken);
        return records.Where(r => Owns(r.CertificateId) && r.Status is "issued" or "renewed")
            .Select(r => r.CertificateId).ToArray();
    }

    private void RequireEnabled()
    {
        if (!options.Enabled)
        {
            throw new ApiException(503, "demo_disabled", "The runtime demo is disabled. Set CERT_DEMO_ENABLED=1 in a supervised environment.");
        }
    }

    public void Dispose()
    {
        foreach (var credential in _credentials.Values) { credential.Dispose(); }
        _gate.Dispose();
    }
}
