using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;

namespace CertificateAgent;

public sealed class HostedAgentClient(HttpClient client, AgentOptions options, TokenCredential credential)
{
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private string? _session;
    private bool _loaded;
    private string SessionPath => Path.Combine(
        Environment.GetEnvironmentVariable("CERTAGENT_DATA_DIR") ?? Path.Combine(Path.GetTempPath(), "certificate-agent"),
        "portal-hosted-session.json");

    public async Task<JsonElement> SendAsync(AgentCommand command, CancellationToken ct)
    {
        await _sessionGate.WaitAsync(ct);
        try { return await SendCoreAsync(command, ct); }
        finally { _sessionGate.Release(); }
    }

    private async Task<JsonElement> SendCoreAsync(AgentCommand command, CancellationToken ct)
    {
        if (!_loaded)
        {
            if (File.Exists(SessionPath))
            {
                var saved = JsonSerializer.Deserialize<PortalSession>(await File.ReadAllTextAsync(SessionPath, ct)) ??
                    throw new InvalidDataException("The portal's hosted session record is invalid.");
                if (saved.Version == options.AgentVersion) { _session = saved.Id; }
            }
            _loaded = true;
        }
        var token = await credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]), ct);
        // A Foundry session is tied to its caller. The portal must create its
        // own session using its managed identity, not reuse an operator's CLI
        // session. Only this public handle is saved here; keys stay in Key Vault.
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{options.ProjectEndpoint}/agents/{Uri.EscapeDataString(options.AgentName)}/endpoint/protocols/invocations" +
            "?api-version=v1" + (_session is null ? "" : $"&agent_session_id={Uri.EscapeDataString(_session)}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        request.Content = JsonContent.Create(command);
        // There is no local or prompt-agent fallback. These bytes must cross
        // Foundry's authenticated endpoint and execute the deployed .NET host.
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var diagnostic = "";
            if (response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                try
                {
                    using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                    var detail = body.RootElement.TryGetProperty("error", out var nested) ? nested : body.RootElement;
                    if (detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("code", out var code) &&
                        code.ValueKind == JsonValueKind.String &&
                        System.Text.RegularExpressions.Regex.IsMatch(code.GetString()!, "^[A-Za-z0-9._-]{1,80}$"))
                    {
                        diagnostic = $" ({code.GetString()})";
                    }
                }
                catch (JsonException) { diagnostic = " (unreadable upstream error)"; }
            }
            throw new ApiException(502, "hosted_agent_unavailable",
                $"Foundry hosted execution returned HTTP {(int)response.StatusCode}{diagnostic}. No local authentication check was substituted.");
        }
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (result.TryGetProperty("code", out var error))
        {
            throw new ApiException(502, error.GetString() ?? "hosted_operation_failed",
                result.GetProperty("message").GetString() ?? "The hosted operation failed.");
        }
        var session = response.Headers.TryGetValues("x-agent-session-id", out var values) ? values.SingleOrDefault() : null;
        if (session is null || !System.Text.RegularExpressions.Regex.IsMatch(session, "^[A-Za-z0-9_-]{16,128}$") ||
            _session is not null && _session != session)
        {
            throw new ApiException(502, "hosted_session_invalid", "Foundry did not confirm the portal's own hosted session. No local execution was substituted.");
        }
        if (_session is null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SessionPath)!);
            var temporary = SessionPath + ".tmp";
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(new PortalSession(session, options.AgentVersion)), ct);
            File.Move(temporary, SessionPath, true);
            _session = session;
        }
        return result;
    }

    private sealed record PortalSession(string Id, string Version);
}
