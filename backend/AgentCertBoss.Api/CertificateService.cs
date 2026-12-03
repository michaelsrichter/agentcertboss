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
        var record = CreateRecord(certificate, request.Agent, request.Metadata, "issued");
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
        string? agentIdentityId,
        string? blueprintId,
        string? status,
        CancellationToken cancellationToken = default)
    {
        var certificates = (await RefreshExpiredAsync(cancellationToken)).Certificates;
        return certificates
            .Where(record => agentIdentityId is null || record.Agent.AgentIdentityId == agentIdentityId)
            .Where(record => blueprintId is null || record.Agent.AgentIdentityBlueprintId == blueprintId)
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
        using var renewedCertificate = authority.CreateClientCertificate(
            request.CsrBase64,
            request.Subject ?? previous.Subject,
            policy,
            request.San ?? []);
        var metadata = new Dictionary<string, string>(previous.Metadata, StringComparer.Ordinal)
        {
            ["renewalReason"] = request.Reason
        };
        ValidateMetadata(request.Metadata);
        foreach (var item in request.Metadata)
        {
            metadata[item.Key] = item.Value;
        }

        var renewed = CreateRecord(renewedCertificate, previous.Agent, metadata, "renewed");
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
                Certificates = [renewed, .. state.Certificates],
                Events = AddEvent(state.Events, renewed, "renewed",
                    $"Certificate renewed with a new key; the previous certificate remains active.")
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
        if (!RevokeReasons.Contains(request.Reason))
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
        AgentMetadata agent,
        Dictionary<string, string> metadata,
        string status)
    {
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
            Agent = agent,
            Metadata = metadata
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
            AgentIdentityId = record.Agent.AgentIdentityId,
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

        if (request.Agent is null ||
            request.Policy is null ||
            request.Metadata is null ||
            request.San is null)
        {
            throw new ApiException(400, "invalid_request", "Agent, policy, metadata, and subject names must not be null.");
        }

        if (string.IsNullOrWhiteSpace(request.CsrBase64) || string.IsNullOrWhiteSpace(request.Subject))
        {
            throw new ApiException(400, "invalid_request", "A CSR and subject are required.");
        }

        if (string.IsNullOrWhiteSpace(request.Agent.AgentName) ||
            string.IsNullOrWhiteSpace(request.Agent.AgentIdentityId) ||
            string.IsNullOrWhiteSpace(request.Agent.AgentIdentityBlueprintId) ||
            string.IsNullOrWhiteSpace(request.Agent.Sponsor))
        {
            throw new ApiException(400, "invalid_agent", "Agent name, identity IDs, and sponsor alias are required.");
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(
                request.Agent.AgentName, "^[a-zA-Z0-9-]{1,128}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant) ||
            request.Subject != $"CN={request.Agent.AgentName}")
        {
            throw new ApiException(400, "invalid_subject", "Use a simple agent name as the certificate subject.");
        }

        if (request.Agent.AgentName.Length > 128 ||
            request.Agent.AgentIdentityId.Length > 128 ||
            request.Agent.AgentIdentityBlueprintId.Length > 128 ||
            request.Agent.Sponsor.Length > 80 ||
            request.Agent.Owner?.Length > 80)
        {
            throw new ApiException(400, "invalid_agent", "Agent metadata exceeds the allowed length.");
        }

        if (request.Agent.Sponsor.Contains('@') || request.Agent.Owner?.Contains('@') == true)
        {
            throw new ApiException(400, "personal_data_not_allowed", "Use a non-identifying sponsor or owner alias, not an email address.");
        }

        if (request.Agent.AgentName.Contains('@') ||
            request.Agent.AgentIdentityId.Contains('@') ||
            request.Agent.AgentIdentityBlueprintId.Contains('@'))
        {
            throw new ApiException(400, "personal_data_not_allowed", "Agent names and IDs must not contain contact details.");
        }

        if (request.Policy.Template != "EntraAgentClientAuth" ||
            request.Policy.KeyLength is not (2048 or 3072 or 4096) ||
            request.Policy.KeyType != "RSA" ||
            request.Policy.ExportablePrivateKey)
        {
            throw new ApiException(400, "invalid_policy", "Use an approved RSA key size and a non-exportable key policy.");
        }

        ValidateMetadata(request.Metadata);

        if (request.San.Length > 10 || request.San.Any(value =>
                string.IsNullOrWhiteSpace(value) || value.Length > 255 || value.Contains('@')))
        {
            throw new ApiException(400, "invalid_san", "Use up to 10 short, non-identifying subject alternative names.");
        }

        var agentSan = $"URI:agentid://{request.Agent.AgentName}";
        if (!request.San.Any(san =>
                san.TrimEnd('/').Equals(agentSan, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ApiException(400, "agent_san_required",
                "The CSR must include the agent identity URI that matches the agent name.");
        }
    }

    private static void ValidateMetadata(Dictionary<string, string> metadata)
    {
        var permittedMetadata = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            ["businessUnit"] = new(["Demo"]),
            ["workloadType"] = new(["FoundryAgent"]),
            ["environment"] = new(["local-demo", "test"])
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
