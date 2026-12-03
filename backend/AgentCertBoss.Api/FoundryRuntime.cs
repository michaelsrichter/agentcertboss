using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace AgentCertBoss.Api;

public sealed record FoundryCredential(string CertificateId, Guid GraphKeyId, string Registration);
public sealed record FoundryCallRequest(string CertificateId, string AssetId);
public sealed record FoundryRegistrationRequest(string SignerCertificateId);
public sealed record FoundryTransportResult(int StatusCode, string ResponseBody, string Stage = "maintenance-api");
public sealed record FoundryMonthlyUsage(string Month, int Attempts);

public sealed class FoundryRuntime(
    CertificateService certificates,
    CertificateAuthority authority,
    AgentCertificateClient entra,
    FoundryAgentClient agent,
    FoundryOptions options,
    ILogger<FoundryRuntime> logger,
    RequestTelemetry? telemetry = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string DirectoryPath => Path.Combine(options.DataDirectory, "foundry");
    private string ManifestPath => Path.Combine(DirectoryPath, "credentials.json");
    private string UsagePath => Path.Combine(DirectoryPath, "monthly-usage.json");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<object> StatusAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return new
            {
                enabled = options.Enabled,
                projectEndpoint = options.ProjectEndpoint,
                agentName = options.AgentName,
                agentVersion = options.AgentVersion,
                agentIdentityId = options.AgentIdentityId,
                agentIdentityBlueprintId = options.BlueprintId,
                apiAudience = options.ApiAudience,
                credentialStorage = "encrypted-pfx-server-only",
                graphAuthority = "hosting-identity-credential-only-patch",
                graphWriteStrategy = "preserve-key-collection-and-confirm-readback",
                graphPermission = "AgentIdentityBlueprint.AddRemoveCreds.All",
                graphPermissionScope = "tenant-wide credential management; runtime targets one fixed blueprint",
                registrationBlocker = options.RegistrationBlocker,
                monthlyCallLimit = options.MonthlyCallLimit,
                monthlyCallAttempts = ReadUsage().Attempts,
                credentials = ReadManifest()
            };
        }
        finally { _gate.Release(); }
    }

    public bool Owns(string id) => options.Enabled && ReadManifest().Any(c => c.CertificateId == id);

    public async Task<bool> AllowsMtlsAsync(CertificateRecord record, CancellationToken cancellationToken)
    {
        if (!options.Enabled || record.Agent.AgentIdentityId != options.AgentIdentityId ||
            record.Agent.AgentIdentityBlueprintId != options.BlueprintId) { return false; }
        // Local lifecycle status is checked by the caller before this registration check.
        await _gate.WaitAsync(cancellationToken);
        try { return ReadManifest().Any(c => c.CertificateId == record.CertificateId && c.Registration == "verified"); }
        finally { _gate.Release(); }
    }

    public async Task<object> IssueAsync(string? previousId, CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var manifest = ReadManifest();
            if (manifest.Length >= 8) { throw new ApiException(429, "foundry_credential_limit", "This demonstration supports eight persisted credentials. Ask the operator to reconcile and archive old credentials."); }
            var previous = previousId is null ? null : Find(manifest, previousId);
            if (previous is null && manifest.Length > 0)
            {
                foreach (var existing in manifest)
                {
                    var existingRecord = await certificates.GetAsync(existing.CertificateId, cancellationToken);
                    if (existingRecord.Status is "issued" or "renewed")
                    {
                        throw new ApiException(409, "foundry_bootstrap_exists",
                            "An active credential already exists. Rotate it or reconcile its registration. Recovery enrollment is allowed only after every existing certificate becomes inactive.");
                    }
                }
            }
            if (previous is not null && previous.Registration != "verified")
            {
                throw new ApiException(409, "registration_required", "Only a verified credential can authorize key rotation.");
            }
            if (previous is not null)
            {
                var oldRecord = await certificates.GetAsync(previous.CertificateId, cancellationToken);
                if (oldRecord.Status is not ("issued" or "renewed"))
                {
                    throw new ApiException(409, "certificate_inactive", "An inactive certificate cannot authorize rotation.");
                }
            }
            using var rsa = RSA.Create(2048);
            var csr = new CertificateRequest($"CN={options.AgentName}", rsa,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var uri = $"agentid://{options.AgentIdentityId}";
            var nameUri = $"agentid://{options.AgentName}";
            var san = new SubjectAlternativeNameBuilder();
            san.AddUri(new Uri(uri));
            san.AddUri(new Uri(nameUri));
            csr.CertificateExtensions.Add(san.Build());
            var record = previous is null
                ? await certificates.EnrollAsync(new CsrEnrollmentRequest
                {
                    CsrBase64 = Convert.ToBase64String(csr.CreateSigningRequest()),
                    Subject = csr.SubjectName.Name!,
                    San = [$"URI:{uri}", $"URI:{nameUri}"],
                    Agent = new AgentMetadata
                    {
                        AgentName = options.AgentName,
                        AgentIdentityId = options.AgentIdentityId,
                        AgentIdentityBlueprintId = options.BlueprintId,
                        Sponsor = "demo-operator"
                    }
                }, cancellationToken)
                : await certificates.RenewAsync(previous.CertificateId, new CsrRenewalRequest
                {
                    CsrBase64 = Convert.ToBase64String(csr.CreateSigningRequest()),
                    Subject = csr.SubjectName.Name!,
                    San = [$"URI:{uri}", $"URI:{nameUri}"],
                    Reason = "key_rotation"
                }, cancellationToken);
            using var publicCertificate = X509Certificate2.CreateFromPem(record.CertificatePem);
            using var withKey = publicCertificate.CopyWithPrivateKey(rsa);
            System.IO.Directory.CreateDirectory(DirectoryPath);
            await File.WriteAllBytesAsync(KeyPath(record.CertificateId),
                withKey.Export(X509ContentType.Pkcs12, options.Password), cancellationToken);
            var pending = new FoundryCredential(record.CertificateId, Guid.NewGuid(), "pending-registration");
            manifest = [.. manifest, pending];
            WriteManifest(manifest);
            if (previous is not null)
            {
                using var signer = Load(previous.CertificateId);
                var added = await entra.AddKeyAsync(signer, publicCertificate, pending.GraphKeyId, cancellationToken);
                var actualId = added.GetProperty("keyId").GetGuid();
                pending = pending with { GraphKeyId = actualId, Registration = "registered-awaiting-verification" };
                WriteManifest(manifest.Select(c => c.CertificateId == pending.CertificateId ? pending : c).ToArray());
            }
            return new { certificate = record, credential = pending, publicKey = AgentCertificateClient.PublicKey(publicCertificate, pending.GraphKeyId) };
        }
        finally { _gate.Release(); }
    }

    public async Task<object> PublicCredentialAsync(string id, CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var credential = Find(ReadManifest(), id);
            using var certificate = Load(id);
            return new
            {
                credential,
                certificate = await certificates.GetAsync(id, cancellationToken),
                publicKey = AgentCertificateClient.PublicKey(certificate, credential.GraphKeyId)
            };
        }
        finally { _gate.Release(); }
    }

    public async Task<object> DiagnoseGraphAsync(string id, CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var credential = Find(ReadManifest(), id);
            var record = await certificates.GetAsync(id, cancellationToken);
            if (credential.Registration != "verified" || record.Status is not ("issued" or "renewed"))
            {
                throw new ApiException(409, "registration_required", "Use a verified active credential for the read-only Graph probe.");
            }
            using var certificate = Load(id);
            return await entra.DiagnoseGraphAsync(certificate, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task<FoundryCredential> RegisterAsync(string id, FoundryRegistrationRequest request, CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var manifest = ReadManifest();
            var pending = Find(manifest, id);
            var signerCredential = Find(manifest, request.SignerCertificateId);
            if (pending.Registration != "pending-registration" || id == request.SignerCertificateId ||
                signerCredential.Registration != "verified")
            {
                throw new ApiException(409, "registration_required", "Retry only a pending credential, using a different verified signer.");
            }
            var record = await certificates.GetAsync(id, cancellationToken);
            var signerRecord = await certificates.GetAsync(request.SignerCertificateId, cancellationToken);
            if (record.Status is not ("issued" or "renewed") || signerRecord.Status is not ("issued" or "renewed"))
            {
                throw new ApiException(409, "certificate_inactive", "Registration requires an active replacement and signer.");
            }
            using var signer = Load(request.SignerCertificateId);
            using var replacement = Load(id);
            var added = await entra.AddKeyAsync(signer, replacement, pending.GraphKeyId, cancellationToken);
            var registered = pending with { GraphKeyId = added.GetProperty("keyId").GetGuid(), Registration = "registered-awaiting-verification" };
            WriteManifest(manifest.Select(c => c.CertificateId == id ? registered : c).ToArray());
            return registered;
        }
        finally { _gate.Release(); }
    }

    public async Task<object> VerifyAsync(string id, CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var manifest = ReadManifest();
            var credential = Find(manifest, id);
            var record = await certificates.GetAsync(id, cancellationToken);
            if (record.Status is not ("issued" or "renewed")) { throw new ApiException(409, "certificate_inactive", "Do not verify a retired certificate."); }
            using var certificate = Load(id);
            var token = await entra.AgentTokenAsync(certificate, cancellationToken);
            var result = await TokenCallAsync(token, "P-103", cancellationToken);
            if (result.StatusCode != 200)
            {
                throw new ApiException(502, "agent_authorization_failed",
                    $"The certificate obtained a token but the maintenance API returned {result.StatusCode}. Check the API role assignment and agent identity.");
            }
            WriteManifest(manifest.Select(c => c.CertificateId == id ? credential with { Registration = "verified" } : c).ToArray());
            return new
            {
                verified = true,
                certificateId = id,
                record.ThumbprintSha256,
                credential.GraphKeyId,
                agentIdentityId = options.AgentIdentityId,
                blueprintId = options.BlueprintId,
                tokenApiStatus = result.StatusCode
            };
        }
        finally { _gate.Release(); }
    }

    public async Task<CertificateRecord> RetireAsync(string id, RevokeCertificateRequest request, CancellationToken cancellationToken)
    {
        RequireEnabled();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var manifest = ReadManifest();
            var credential = Find(manifest, id);
            if (credential.Registration == "removed") { throw new ApiException(409, "certificate_inactive", "The credential is already retired and removed from Graph."); }
            FoundryCredential? replacement = null;
            foreach (var candidate in manifest.Where(c => c.CertificateId != id && c.Registration == "verified").Reverse())
            {
                var candidateRecord = await certificates.GetAsync(candidate.CertificateId, cancellationToken);
                if (candidateRecord.Status is "issued" or "renewed")
                {
                    replacement = candidate;
                    break;
                }
            }
            if (replacement is null) { throw new ApiException(409, "replacement_required", "Verify an active replacement before retiring this credential."); }
            var record = await certificates.GetAsync(id, cancellationToken);
            if (record.Status is not ("retired" or "revoked"))
            {
                record = await certificates.RevokeAsync(id, request, cancellationToken);
            }
            WriteManifest(manifest.Select(c => c.CertificateId == id ? credential with { Registration = "removal-pending" } : c).ToArray());
            // Keep the encrypted key for the retired-key denial demonstration; authorize removal with the replacement.
            using var signer = Load(replacement.CertificateId);
            await entra.RemoveKeyAsync(signer, credential.GraphKeyId, cancellationToken);
            WriteManifest(manifest.Select(c => c.CertificateId == id ? credential with { Registration = "removed" } : c).ToArray());
            return record;
        }
        finally { _gate.Release(); }
    }

    public async Task<object> InvokeAsync(FoundryCallRequest request, CancellationToken cancellationToken)
    {
        RequireEnabled();
        if (string.IsNullOrWhiteSpace(request.AssetId) || !MaintenanceAuthorization.IsValidAssetId(request.AssetId))
        {
            throw new ApiException(400, "invalid_asset_id", "Use an asset ID such as P-103.");
        }
        using var requestLog = telemetry?.Start();
        // Do not hold this gate during the TLS request: its authorization also reads the manifest.
        FoundryCredential credential;
        X509Certificate2 certificate;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            credential = Find(ReadManifest(), request.CertificateId);
            ReserveModelCall();
            certificate = Load(request.CertificateId);
        }

        finally { _gate.Release(); }
        using (certificate)
        {
            var result = await agent.RunAsync(request.AssetId, async () =>
            {
                FoundryTransportResult tokenResult;
                var tokenStarted = Stopwatch.GetTimestamp();
                try
                {
                    // Intentionally fresh tokens, including for the retired-key denial demonstration.
                    var token = await entra.AgentTokenAsync(certificate, cancellationToken);
                    tokenResult = await TokenCallAsync(token, request.AssetId, cancellationToken);
                }
                catch (ApiException error) when (error.Code == "entra_token_denied")
                {
                    logger.LogWarning("Entra denied certificate {CertificateId} for agent {AgentId}.", credential.CertificateId, options.AgentIdentityId);
                    tokenResult = new FoundryTransportResult(error.UpstreamStatusCode ?? 502, error.Message, "entra-token-endpoint; maintenance API not called");
                }
                requestLog?.Flow(true, tokenResult.StatusCode, Stopwatch.GetElapsedTime(tokenStarted));
                FoundryTransportResult mtls;
                var mtlsStarted = Stopwatch.GetTimestamp();
                try
                {
                    mtls = await MtlsCallAsync(certificate, request.AssetId, cancellationToken);
                }
                catch (HttpRequestException error)
                {
                    logger.LogWarning(error, "mTLS transport failed for certificate {CertificateId}; no API response was received.",
                        credential.CertificateId);
                    mtls = new FoundryTransportResult(0,
                        "The TLS connection or client-certificate handshake failed. No maintenance API response was received.",
                        "mtls-handshake-or-transport; no HTTP response");
                }
                requestLog?.Flow(false, mtls.StatusCode, Stopwatch.GetElapsedTime(mtlsStarted));
                var record = await certificates.GetAsync(request.CertificateId, cancellationToken);
                return new
                {
                    certificateId = request.CertificateId,
                    record.ThumbprintSha256,
                    graphKeyId = credential.GraphKeyId,
                    registration = credential.Registration,
                    agentIdentityId = options.AgentIdentityId,
                    blueprintId = options.BlueprintId,
                    token = tokenResult,
                    mtls,
                    monitoring = new { traceId = requestLog?.TraceId, destination = "Azure Monitor", loggingEnabled = telemetry?.Enabled == true },
                    simulatedMaintenanceData = true
                };
            }, cancellationToken);
            requestLog?.MarkCompleted();
            return result;
        }
    }

    private FoundryMonthlyUsage ReadUsage()
    {
        var month = DateTimeOffset.UtcNow.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        if (!File.Exists(UsagePath)) { return new FoundryMonthlyUsage(month, 0); }
        var usage = JsonSerializer.Deserialize<FoundryMonthlyUsage>(File.ReadAllText(UsagePath), JsonOptions)
            ?? throw new InvalidOperationException("Foundry monthly usage could not be read.");
        if (usage.Attempts < 0 || !System.Text.RegularExpressions.Regex.IsMatch(usage.Month, @"^\d{4}-\d{2}$"))
        {
            throw new InvalidOperationException("Foundry monthly usage is invalid.");
        }
        return usage.Month == month ? usage : new FoundryMonthlyUsage(month, 0);
    }

    private void ReserveModelCall()
    {
        var usage = ReadUsage();
        if (usage.Attempts >= options.MonthlyCallLimit)
        {
            throw new ApiException(429, "foundry_monthly_limit",
                "The monthly paid Foundry demo limit has been reached. It resets next UTC calendar month; certificate management and documentation remain available.");
        }
        System.IO.Directory.CreateDirectory(DirectoryPath);
        var temporary = UsagePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(usage with { Attempts = usage.Attempts + 1 }, JsonOptions));
        File.Move(temporary, UsagePath, true);
    }

    private async Task<FoundryTransportResult> TokenCallAsync(string token, string asset, CancellationToken cancellationToken)
    {
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"http://127.0.0.1:{options.HttpPort}/maintenance/actions?assetId={Uri.EscapeDataString(asset)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, cancellationToken);
        return new FoundryTransportResult((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private async Task<FoundryTransportResult> MtlsCallAsync(X509Certificate2 certificate, string asset, CancellationToken cancellationToken)
    {
        using var handler = new HttpClientHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ClientCertificateOptions = ClientCertificateOption.Manual,
            ServerCertificateCustomValidationCallback = (_, server, _, errors) =>
                server is not null &&
                (errors & (SslPolicyErrors.RemoteCertificateNameMismatch | SslPolicyErrors.RemoteCertificateNotAvailable)) == 0 &&
                authority.ValidateServerCertificate(server)
        };
        handler.ClientCertificates.Add(certificate);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        using var response = await client.GetAsync(
            $"https://127.0.0.1:{options.MtlsPort}/maintenance/actions-mtls?assetId={Uri.EscapeDataString(asset)}", cancellationToken);
        return new FoundryTransportResult((int)response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken), "mtls-maintenance-api");
    }

    private FoundryCredential[] ReadManifest() => File.Exists(ManifestPath)
        ? JsonSerializer.Deserialize<FoundryCredential[]>(File.ReadAllText(ManifestPath), JsonOptions)
            ?? throw new InvalidOperationException("Foundry credential manifest is invalid.")
        : [];

    private void WriteManifest(FoundryCredential[] credentials)
    {
        var temporary = ManifestPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(credentials, JsonOptions));
        File.Move(temporary, ManifestPath, true);
    }

    private string KeyPath(string id)
    {
        if (!id.StartsWith("cert_", StringComparison.Ordinal) || !Guid.TryParseExact(id[5..], "N", out _))
        {
            throw new ApiException(400, "invalid_certificate_id", "Use an issued certificate ID.");
        }
        return Path.Combine(DirectoryPath, id + ".pfx");
    }

    private X509Certificate2 Load(string id) => X509CertificateLoader.LoadPkcs12FromFile(
        KeyPath(id), options.Password, OperatingSystem.IsWindows() ? X509KeyStorageFlags.UserKeySet : X509KeyStorageFlags.EphemeralKeySet);

    private static FoundryCredential Find(FoundryCredential[] manifest, string id) =>
        manifest.SingleOrDefault(c => c.CertificateId == id)
            ?? throw new ApiException(404, "foundry_key_not_found", "This runtime does not own that Foundry credential.");

    private void RequireEnabled()
    {
        if (!options.Enabled) { throw new ApiException(503, "foundry_disabled", "Foundry integration is not configured. The scripted agent lab is separate."); }
    }
}
