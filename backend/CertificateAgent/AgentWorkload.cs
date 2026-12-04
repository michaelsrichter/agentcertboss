using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;

namespace CertificateAgent;

public interface IAgentReasoner
{
    Task<string> RunAsync(Func<Task<AgentToolResult>> check, CancellationToken ct);
}

public sealed class AgentWorkload(
    AgentOptions options, PkiClient pki, CredentialVault vault, AgentCertificateClient entra,
    RequestTelemetry telemetry, IAgentReasoner reasoner, TokenCredential hostIdentity, HttpClient http,
    ICertificateTransport certificateTransport)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<object> ExecuteAsync(AgentCommand command, CancellationToken ct)
    {
        // This method runs IN Foundry. The portal only forwards commands; it
        // cannot load a private key or pretend to be the certificate client.
        await _gate.WaitAsync(ct);
        try
        {
            var state = await vault.ReadAsync(ct);
            return command.Operation switch
            {
                "status" => await StatusAsync(state, ct),
                "enroll" => await IssueAsync(state, null, ct),
                "renew" => await IssueAsync(state, Find(state, command.CertificateId), ct),
                "register" => await RegisterAsync(state, Find(state, command.CertificateId), ct),
                "verify" => await VerifyAsync(state, Find(state, command.CertificateId), ct),
                "retire" => await RetireAsync(state, Find(state, command.CertificateId), ct),
                "run" => await RunAsync(state, command, ct),
                _ => throw new ApiException(400, "unknown_operation", "Choose a documented certificate-agent action.")
            };
        }
        finally { _gate.Release(); }
    }

    private async Task<object> StatusAsync(CredentialState state, CancellationToken ct)
    {
        var credentials = new List<object>();
        foreach (var credential in state.Credentials)
        {
            credentials.Add(new
            {
                credential.CertificateId,
                credential.GraphKeyId,
                credential.Registration,
                record = await pki.GetAsync(credential.CertificateId, ct)
            });
        }
        return new
        {
            enabled = true,
            hostingStatus = "active",
            options.HostingMode,
            practiceModel = reasoner is PracticeReasoner,
            options.ProjectEndpoint,
            options.AgentName,
            options.AgentVersion,
            options.AgentIdentityId,
            agentIdentityBlueprintId = options.BlueprintId,
            options.PkiUrl,
            options.MonthlyCallLimit,
            monthlyCallAttempts = CurrentUsage(state).Attempts,
            credentials
        };
    }

    private async Task<object> IssueAsync(CredentialState state, AgentCredential? previous, CancellationToken ct)
    {
        if (state.Credentials.Length >= 4)
        {
            throw new ApiException(429, "credential_limit", "This small demo keeps four protected keys. Archive old keys before creating more.");
        }
        if (previous is null)
        {
            foreach (var existing in state.Credentials)
            {
                if (Active(await pki.GetAsync(existing.CertificateId, ct)))
                {
                    throw new ApiException(409, "active_credential_exists", "Rotate the current active certificate instead of bootstrapping another.");
                }
            }
        }
        else if (previous.Registration != "verified" || !Active(await pki.GetAsync(previous.CertificateId, ct)))
        {
            throw new ApiException(409, "active_signer_required", "Verify an active certificate before rotating it.");
        }

        // The key pair is born in this hosted process. Only the signed CSR,
        // containing its public half, crosses the PKI service boundary.
        using var key = RSA.Create(2048);
        var csr = new CertificateRequest("CN=certificate-agent", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddUri(new Uri("urn:demo:maintenance-workload"));
        csr.CertificateExtensions.Add(san.Build());
        var record = await pki.EnrollAsync(csr, ["URI:urn:demo:maintenance-workload"], previous?.CertificateId, ct);
        using var publicCertificate = X509Certificate2.CreateFromPem(record.CertificatePem);
        using var withKey = publicCertificate.CopyWithPrivateKey(key);
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var pending = new AgentCredential(record.CertificateId, Guid.NewGuid(), "pending-registration",
            Convert.ToBase64String(withKey.Export(X509ContentType.Pkcs12, password)), password);

        // Save before Graph writes. An uncertain registration can then be
        // reconciled using THIS exact key, without issuing another certificate.
        await vault.SaveAsync(state with { Credentials = [.. state.Credentials, pending] }, ct);
        return new { certificate = record, credential = Public(pending) };
    }

    private async Task<object> RegisterAsync(CredentialState state, AgentCredential credential, CancellationToken ct)
    {
        if (!Active(await pki.GetAsync(credential.CertificateId, ct)) || credential.Registration == "removed")
        {
            throw new ApiException(409, "certificate_inactive", "Register only a certificate that is still active and within its valid dates.");
        }
        using var certificate = Load(credential);
        var signer = await FindSignerAsync(state, credential.CertificateId, ct);
        if (signer is null) { await entra.RegisterInitialAsync(certificate, credential.GraphKeyId, ct); }
        else
        {
            using var signerCertificate = Load(signer);
            var registered = await entra.AddKeyAsync(signerCertificate, certificate, credential.GraphKeyId, ct);
            credential = credential with { GraphKeyId = registered.GetProperty("keyId").GetGuid() };
        }
        await UpdateAsync(state, credential with { Registration = "registered-awaiting-verification" }, ct);
        return new { registered = true, credential = Public(credential), next = "Verify with a fresh certificate-backed token." };
    }

    private async Task<object> VerifyAsync(CredentialState state, AgentCredential credential, CancellationToken ct)
    {
        var record = await pki.GetAsync(credential.CertificateId, ct);
        if (!Active(record)) { throw new ApiException(409, "certificate_inactive", "This certificate is inactive or expired."); }
        using var certificate = Load(credential);
        var token = await entra.AgentTokenAsync(certificate, ct);
        var status = await TokenCallAsync(token, "P-103", ct);
        if (status.Status != 200)
        {
            throw new ApiException(502, "agent_role_missing", $"The new child token reached the API, but the API returned HTTP {status.Status}.");
        }
        // This public binding is stored by the TARGET API, not the CA. It
        // connects the exact certificate to a child identity after a real
        // token check. A SAN string or a model claim cannot grant this access.
        await WriteBindingAsync(record, true, ct);
        await UpdateAsync(state, credential with { Registration = "verified" }, ct);
        return new { verified = true, credential.CertificateId, tokenApiStatus = status.Status, record.NotAfter };
    }

    private async Task<object> RetireAsync(CredentialState state, AgentCredential credential, CancellationToken ct)
    {
        var signer = await FindSignerAsync(state, credential.CertificateId, ct) ??
            throw new ApiException(409, "replacement_required", "Verify a replacement before retiring the old certificate.");
        var record = await pki.GetAsync(credential.CertificateId, ct);
        if (record.Status is not ("retired" or "revoked")) { record = await pki.RetireAsync(credential.CertificateId, ct); }
        await WriteBindingAsync(record, false, ct);
        using var signerCertificate = Load(signer);
        await entra.RemoveKeyAsync(signerCertificate, credential.GraphKeyId, ct);
        await UpdateAsync(state, credential with { Registration = "removed" }, ct);
        return new { retired = true, credential.CertificateId };
    }

    private async Task<object> RunAsync(CredentialState state, AgentCommand command, CancellationToken ct)
    {
        if (!MaintenanceAuthorization.IsValidAssetId(command.AssetId) || command.Flow is not ("both" or "token" or "mtls"))
        {
            throw new ApiException(400, "invalid_check", "Use an asset such as P-103 and choose token, mtls, or both.");
        }
        var credential = Find(state, command.CertificateId);
        var usage = CurrentUsage(state);
        if (usage.Attempts >= options.MonthlyCallLimit) { throw new ApiException(429, "monthly_limit", "The monthly model-call allowance has been reached."); }
        await vault.SaveAsync(usage with { Attempts = usage.Attempts + 1 }, ct);
        using var certificate = Load(credential);
        using var requestLog = telemetry.Start(command.Flow);
        AgentToolResult? evidence = null;
        var calls = 0;
        var answer = await reasoner.RunAsync(async () =>
        {
            // The approved tool has no model-controlled URL, certificate or
            // asset argument. One bounded tool call uses the visitor's choice.
            if (Interlocked.Increment(ref calls) != 1) { throw new ApiException(502, "unexpected_tool_repeat", "The model requested the same certificate check more than once."); }
            FlowResult? token = null;
            FlowResult? mtls = null;
            if (command.Flow is "both" or "token")
            {
                var started = Stopwatch.GetTimestamp();
                (int Status, string Body) observed;
                var stage = "remote-maintenance-api";
                try
                {
                    var bearer = await entra.AgentTokenAsync(certificate, ct);
                    observed = await TokenCallAsync(bearer, command.AssetId, ct);
                }
                catch (ApiException error) when (error.Code == "entra_token_denied")
                {
                    observed = (error.UpstreamStatusCode ?? 502, "Entra rejected this certificate. The maintenance API was not called.");
                    stage = "entra-token-endpoint";
                }
                var span = requestLog.Flow(true, observed.Status, Stopwatch.GetElapsedTime(started));
                token = Result(observed, stage, requestLog.TraceId, span);
            }
            if (command.Flow is "both" or "mtls")
            {
                var started = Stopwatch.GetTimestamp();
                (int Status, string Body) observed;
                try { observed = await certificateTransport.CallAsync(certificate, command.AssetId, ct); }
                catch (HttpRequestException)
                {
                    observed = (0, "The TLS connection failed. No HTTP response was received.");
                }
                var span = requestLog.Flow(false, observed.Status, Stopwatch.GetElapsedTime(started));
                mtls = Result(observed, "remote-mtls-maintenance-api", requestLog.TraceId, span);
            }
            evidence = new AgentToolResult(credential.CertificateId, options.AgentIdentityId, options.BlueprintId,
                token, mtls, new
                {
                    traceId = requestLog.TraceId,
                    azureMonitorUrl = TraceLinks.AzureMonitor(options.WorkspaceResourceId, requestLog.TraceId, tenantId: options.TenantId),
                    loggingEnabled = telemetry.Enabled
                });
            return evidence;
        }, ct);
        if (evidence is null) { throw new ApiException(502, "tool_not_called", "The model did not run the approved check. No authentication result is claimed."); }
        if (calls != 1) { throw new ApiException(502, "unexpected_tool_count", "The model did not complete exactly one approved tool request."); }
        requestLog.MarkCompleted();
        return new { answer, tool = evidence, runtime = new { options.HostingMode, options.AgentName, options.AgentVersion, practiceModel = reasoner is PracticeReasoner } };
    }

    private FlowResult Result((int Status, string Body) observed, string stage, string traceId, string spanId) =>
        new(observed.Status, stage, traceId, spanId,
            TraceLinks.AzureMonitor(options.WorkspaceResourceId, traceId, spanId, options.TenantId), observed.Body);

    private async Task<(int Status, string Body)> TokenCallAsync(string token, string asset, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{options.MaintenanceUrl}/maintenance/actions?assetId={Uri.EscapeDataString(asset)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
    }

    private async Task WriteBindingAsync(PublicCertificate certificate, bool active, CancellationToken ct)
    {
        var token = await hostIdentity.GetTokenAsync(new TokenRequestContext([$"api://{options.ApiAudience}/.default"]), ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, options.MaintenanceUrl + "/internal/bindings")
        {
            Content = JsonContent.Create(new { certificate.CertificateId, certificate.ThumbprintSha256, agentIdentityId = options.AgentIdentityId, active })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(502, "binding_failed", $"The target API returned HTTP {(int)response.StatusCode} while saving the verified public binding.");
        }
    }

    private Task UpdateAsync(CredentialState state, AgentCredential replacement, CancellationToken ct) =>
        vault.SaveAsync(state with
        {
            Credentials = state.Credentials.Select(item =>
            item.CertificateId == replacement.CertificateId ? replacement : item).ToArray()
        }, ct);
    private async Task<AgentCredential?> FindSignerAsync(CredentialState state, string exclude, CancellationToken ct)
    {
        foreach (var candidate in state.Credentials.Reverse())
        {
            if (candidate.CertificateId != exclude && candidate.Registration == "verified" &&
                Active(await pki.GetAsync(candidate.CertificateId, ct))) { return candidate; }
        }
        return null;
    }
    private static CredentialState CurrentUsage(CredentialState state) =>
        state.Month == DateTimeOffset.UtcNow.ToString("yyyy-MM") ? state :
            state with { Month = DateTimeOffset.UtcNow.ToString("yyyy-MM"), Attempts = 0 };
    private static AgentCredential Find(CredentialState state, string? id) =>
        state.Credentials.SingleOrDefault(item => item.CertificateId == id) ??
        throw new ApiException(404, "credential_not_found", "Select a certificate owned by this hosted agent.");
    private static object Public(AgentCredential item) => new { item.CertificateId, item.GraphKeyId, item.Registration };
    private static bool Active(PublicCertificate item) => item.Status is "issued" or "renewed" &&
        item.NotBefore <= DateTimeOffset.UtcNow && item.NotAfter > DateTimeOffset.UtcNow;
    private static X509Certificate2 Load(AgentCredential item) => X509CertificateLoader.LoadPkcs12(
        Convert.FromBase64String(item.PfxBase64), item.Password, X509KeyStorageFlags.EphemeralKeySet);
}
