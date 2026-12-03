using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace AgentCertBoss.Api;

public sealed class CertificateService(
    ICertificateStore store,
    CertificateAuthority authority,
    TimeProvider timeProvider)
{
    private static readonly HashSet<string> RevokeReasons =
    [
        "key_compromise",
        "cessation_of_operation",
        "superseded",
        "privilege_withdrawn",
        "test_cleanup"
    ];

    public async Task<CertificateRecord> EnrollAsync(
        CsrEnrollmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateEnrollment(request);
        using var certificate = authority.CreateClientCertificate(
            request.CsrBase64, request.Subject, request.Policy, request.San);
        var record = CreateRecord(certificate, request.Owner, request.Metadata, "issued");
        await store.UpdateAsync(state =>
        {
            var updated = state with
            {
                Certificates = [record, .. state.Certificates],
                Events = AddEvent(state.Events, record, "enrolled", "Certificate issued from a signed CSR.")
            };
            return (updated, record);
        }, cancellationToken);
        return record;
    }

    public async Task<IReadOnlyList<CertificateRecord>> ListAsync(
        string? ownerReference,
        string? useCase,
        string? status,
        CancellationToken cancellationToken = default)
    {
        var certificates = (await RefreshExpiredAsync(cancellationToken)).Certificates;
        return certificates
            .Where(record => ownerReference is null || record.Owner?.Reference == ownerReference)
            .Where(record => useCase is null || record.Owner?.UseCase == useCase)
            .Where(record => status is null || record.Status.Equals(status, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public async Task<CertificateRecord> GetAsync(string certificateId, CancellationToken cancellationToken = default)
    {
        return (await RefreshExpiredAsync(cancellationToken)).Certificates.FirstOrDefault(
            record => record.CertificateId == certificateId)
            ?? throw new ApiException(404, "certificate_not_found", "No certificate has that ID.");
    }

    public async Task<CertificateDownloadResponse> DownloadAsync(
        string certificateId,
        string format,
        bool includeChain,
        CancellationToken cancellationToken = default)
    {
        var record = await GetAsync(certificateId, cancellationToken);
        if (format.Equals("der", StringComparison.OrdinalIgnoreCase) && includeChain)
        {
            throw new ApiException(400, "chain_format_unsupported", "Request PEM when the certificate chain is needed.");
        }

        var output = format.ToLowerInvariant() switch
        {
            "pem" => includeChain
                ? string.Join(Environment.NewLine, new[] { record.CertificatePem }.Concat(record.ChainPem))
                : record.CertificatePem,
            "der" => PemToBase64(record.CertificatePem),
            _ => throw new ApiException(400, "unsupported_format", "Use pem or der for certificate downloads.")
        };

        await store.UpdateAsync(state =>
        {
            var updated = state with
            {
                Events = AddEvent(state.Events, record, "downloaded", $"Public certificate downloaded as {format}.")
            };
            return (updated, true);
        }, cancellationToken);
        return new CertificateDownloadResponse
        {
            CertificateId = certificateId,
            Format = format.ToLowerInvariant(),
            ContentBase64 = format.Equals("pem", StringComparison.OrdinalIgnoreCase)
                ? Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes(output))
                : output,
            IncludeChain = includeChain
        };
    }

    public async Task<CertificateRecord> RenewAsync(
        string certificateId,
        CsrRenewalRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || request.Metadata is null)
        {
            throw new ApiException(400, "invalid_request", "A renewal request and metadata are required.");
        }
        var previous = await GetAsync(certificateId, cancellationToken);
        if (previous.Status is "revoked" or "retired" or "expired")
        {
            throw new ApiException(409, "certificate_inactive", "Only an active certificate can be renewed.");
        }

        if (request.Reason is not ("scheduled_rotation" or "key_rotation" or "policy_change"))
        {
            throw new ApiException(400, "invalid_renewal_reason", "Use scheduled_rotation, key_rotation, or policy_change.");
        }

        using var previousCertificate = X509Certificate2.CreateFromPem(previous.CertificatePem);
        using var previousPublicKey = previousCertificate.GetRSAPublicKey()
            ?? throw new ApiException(409, "unsupported_key", "The previous certificate key type is not supported.");
        var policy = new CertificatePolicy
        {
            KeyType = "RSA",
            KeyLength = previousPublicKey.KeySize,
            ValidityDays = 30
        };
        var enrollment = new CsrEnrollmentRequest
        {
            CsrBase64 = request.CsrBase64,
            Subject = request.Subject ?? previous.Subject,
            San = request.San ?? CertificateAuthority.GetSubjectAlternativeNames(previousCertificate),
            Owner = previous.Owner,
            Policy = policy,
            Metadata = request.Metadata
        };
        ValidateEnrollment(enrollment);
        using var renewedCertificate = authority.CreateClientCertificate(
            enrollment.CsrBase64, enrollment.Subject, policy, enrollment.San);
        using var renewedPublicKey = renewedCertificate.GetRSAPublicKey()!;
        if (previousPublicKey.ExportSubjectPublicKeyInfo().AsSpan()
            .SequenceEqual(renewedPublicKey.ExportSubjectPublicKeyInfo()))
        {
            throw new ApiException(400, "key_reuse_not_allowed", "Create a new key and CSR before renewing the certificate.");
        }
        var metadata = new Dictionary<string, string>(previous.Metadata, StringComparer.Ordinal);
        foreach (var item in request.Metadata)
        {
            metadata[item.Key] = item.Value;
        }

        ValidateMetadata(metadata);
        var renewed = CreateRecord(renewedCertificate, previous.Owner, metadata, "renewed");
        await store.UpdateAsync(state =>
        {
            var current = state.Certificates.FirstOrDefault(record => record.CertificateId == certificateId);
            if (current is null)
            {
                throw new ApiException(404, "certificate_not_found", "No certificate has that ID.");
            }
            if (current.Status is not ("issued" or "renewed") || current.NotAfter <= timeProvider.GetUtcNow())
            {
                throw new ApiException(409, "certificate_inactive", "The certificate became inactive before renewal completed.");
            }

            var updated = state with
            {
                // Keep both public certificates active until the caller retires the old one.
                Certificates = [renewed, .. state.Certificates],
                Events = AddEvent(state.Events, renewed, "renewed",
                    $"Certificate renewed for reason {request.Reason}; the previous certificate remains active.")
            };
            return (updated, true);
        }, cancellationToken);
        return renewed;
    }

    public async Task<CertificateRecord> RevokeAsync(
        string certificateId,
        RevokeCertificateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || !RevokeReasons.Contains(request.Reason))
        {
            throw new ApiException(400, "invalid_revocation_reason", "Choose a supported certificate lifecycle reason.");
        }

        if (request.Comment?.Length > 160 ||
            request.Comment?.Contains('@') == true ||
            request.Comment?.Contains("://", StringComparison.Ordinal) == true)
        {
            throw new ApiException(400, "invalid_comment", "Use a short comment without contact details or URLs.");
        }

        var result = await store.UpdateAsync(state =>
        {
            var existing = state.Certificates.FirstOrDefault(record => record.CertificateId == certificateId)
                ?? throw new ApiException(404, "certificate_not_found", "No certificate has that ID.");
            if (existing.Status is "revoked" or "retired")
            {
                throw new ApiException(409, "certificate_inactive", "The certificate is already inactive.");
            }

            var status = request.Reason is "key_compromise" or "privilege_withdrawn" ? "revoked" : "retired";
            var updatedRecord = existing with
            {
                Status = status,
                RevocationReason = request.Reason,
                RevocationComment = request.Comment
            };
            var updated = state with
            {
                Certificates = state.Certificates
                    .Select(record => record.CertificateId == certificateId ? updatedRecord : record)
                    .ToArray(),
                Events = AddEvent(
                    state.Events, updatedRecord, status,
                    $"Certificate {status} for reason {request.Reason}.")
            };
            return (updated, updatedRecord);
        }, cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<CertificateEvent>> ListEventsAsync(
        CancellationToken cancellationToken = default) =>
        (await store.ReadAsync(cancellationToken)).Events;

    public async Task<CertificateRecord?> FindActiveByThumbprintAsync(
        string thumbprintSha256,
        CancellationToken cancellationToken = default)
    {
        var state = await RefreshExpiredAsync(cancellationToken);
        var record = state.Certificates.FirstOrDefault(
            item => item.ThumbprintSha256.Equals(thumbprintSha256, StringComparison.OrdinalIgnoreCase));
        if (record is null ||
            record.Status is "revoked" or "retired" or "expired" ||
            record.NotBefore > timeProvider.GetUtcNow() ||
            record.NotAfter <= timeProvider.GetUtcNow())
        {
            return null;
        }

        return record;
    }

    private CertificateRecord CreateRecord(
        X509Certificate2 certificate,
        CertificateOwner owner,
        Dictionary<string, string> metadata,
        string status)
    {
        // A CSR contains only a public key. Never persist or return a caller's private key.
        return new CertificateRecord
        {
            CertificateId = $"cert_{Guid.NewGuid():N}",
            Status = status,
            SerialNumber = certificate.SerialNumber,
            Issuer = certificate.Issuer,
            Subject = certificate.Subject,
            ThumbprintSha1 = certificate.Thumbprint,
            ThumbprintSha256 = Convert.ToHexString(SHA256.HashData(certificate.RawData)),
            CertificatePem = certificate.ExportCertificatePem(),
            ChainPem = [authority.GetCaCertificatePem()],
            NotBefore = new DateTimeOffset(certificate.NotBefore.ToUniversalTime()),
            NotAfter = new DateTimeOffset(certificate.NotAfter.ToUniversalTime()),
            Owner = owner,
            Metadata = new Dictionary<string, string>(metadata, StringComparer.Ordinal)
        };
    }

    private async Task<CertificateState> RefreshExpiredAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return await store.UpdateAsync(state =>
        {
            var expired = state.Certificates
                .Where(record =>
                    record.Status is "issued" or "renewed" &&
                    record.NotAfter <= now)
                .ToDictionary(record => record.CertificateId);
            if (expired.Count == 0)
            {
                return (state, state);
            }

            var records = state.Certificates
                .Select(record => expired.ContainsKey(record.CertificateId)
                    ? record with { Status = "expired" }
                    : record)
                .ToArray();
            var events = state.Events;
            foreach (var record in expired.Values)
            {
                events = AddEvent(events, record with { Status = "expired" }, "expired",
                    "Certificate validity period ended.");
            }

            var updated = state with { Certificates = records, Events = events };
            return (updated, updated);
        }, cancellationToken);
    }

    private IReadOnlyList<CertificateEvent> AddEvent(
        IReadOnlyList<CertificateEvent> events,
        CertificateRecord record,
        string eventType,
        string detail)
    {
        var next = new CertificateEvent
        {
            Timestamp = timeProvider.GetUtcNow(),
            EventType = eventType,
            CertificateId = record.CertificateId,
            OwnerReference = record.Owner?.Reference ?? "",
            Detail = detail
        };
        return [next, .. events.Take(999)];
    }

    private static void ValidateEnrollment(CsrEnrollmentRequest request)
    {
        if (request is null)
        {
            throw new ApiException(400, "invalid_request", "An enrollment request body is required.");
        }

        if (request.Owner is null ||
            request.Policy is null ||
            request.Metadata is null ||
            request.San is null)
        {
            throw new ApiException(400, "invalid_request", "Owner, policy, metadata, and subject names must not be null.");
        }

        if (string.IsNullOrWhiteSpace(request.CsrBase64) || string.IsNullOrWhiteSpace(request.Subject))
        {
            throw new ApiException(400, "invalid_request", "A CSR and subject are required.");
        }

        if (string.IsNullOrWhiteSpace(request.Owner.Name) ||
            string.IsNullOrWhiteSpace(request.Owner.Reference) ||
            request.Owner.UseCase is not ("service" or "device" or "automation"))
        {
            throw new ApiException(400, "invalid_owner", "Provide a workload name, a reference, and a use case: service, device, or automation.");
        }

        if (request.Owner.Name.Contains('@') || request.Owner.Reference.Contains('@') ||
            request.Owner.Reference.Contains("://", StringComparison.Ordinal))
        {
            throw new ApiException(400, "personal_data_not_allowed", "Use a workload name and reference, not contact details or a URL.");
        }
        if (!System.Text.RegularExpressions.Regex.IsMatch(
                request.Owner.Name, "^[a-zA-Z0-9-]{1,128}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant) ||
            request.Subject != $"CN={request.Owner.Name}")
        {
            throw new ApiException(400, "invalid_subject", "The subject must be CN= followed by the workload name.");
        }
        if (!System.Text.RegularExpressions.Regex.IsMatch(
                request.Owner.Reference, "^[a-zA-Z0-9][a-zA-Z0-9._:-]{0,127}$",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant))
        {
            throw new ApiException(400, "invalid_owner", "Use a short, non-identifying workload reference with letters, digits, dots, colons, hyphens, or underscores.");
        }

        if (request.Policy.Template != "ClientAuthentication" ||
            request.Policy.KeyLength is not (2048 or 3072 or 4096) ||
            request.Policy.KeyType != "RSA" ||
            request.Policy.ExportablePrivateKey)
        {
            throw new ApiException(400, "invalid_policy", "Use an approved RSA key size and a non-exportable key policy.");
        }

        ValidateMetadata(request.Metadata);

        if (request.San.Length > 10 || request.San.Any(value =>
                string.IsNullOrWhiteSpace(value) || value.Length > 255 || value.Contains('@') ||
                value.Any(char.IsControl)))
        {
            throw new ApiException(400, "invalid_san", "Use up to 10 short, non-identifying subject alternative names.");
        }
    }

    private static void ValidateMetadata(Dictionary<string, string> metadata)
    {
        var permittedMetadata = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            ["businessUnit"] = new(["Demo"]),
            ["workloadType"] = new(["service", "device", "automation"]),
            ["environment"] = new(["local-demo", "azure-demo", "test"])
        };

        if (metadata.Count > 3 ||
            metadata.Any(pair =>
                pair.Value is null ||
                !permittedMetadata.TryGetValue(pair.Key, out var allowedValues) ||
                !allowedValues.Contains(pair.Value)))
        {
            throw new ApiException(400, "invalid_metadata", "Use only the approved, non-identifying metadata fields.");
        }
    }

    private static string PemToBase64(string pem)
    {
        using var certificate = X509Certificate2.CreateFromPem(pem);
        return Convert.ToBase64String(certificate.RawData);
    }
}
