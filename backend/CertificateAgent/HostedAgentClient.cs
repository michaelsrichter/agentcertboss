using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;

namespace CertificateAgent;

public sealed class HostedAgentClient(HttpClient client, AgentOptions options, TokenCredential credential)
{
    public async Task<JsonElement> SendAsync(AgentCommand command, CancellationToken ct)
    {
        var token = await credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]), ct);
        var session = Environment.GetEnvironmentVariable("CERTAGENT_SESSION_ID") ??
            throw new InvalidOperationException("Set one fixed Foundry session ID for the shared certificate demonstration.");
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{options.ProjectEndpoint}/agents/{Uri.EscapeDataString(options.AgentName)}/endpoint/protocols/invocations" +
            $"?api-version=v1&agent_session_id={Uri.EscapeDataString(session)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        request.Content = JsonContent.Create(command);
        // There is no local or prompt-agent fallback. These bytes must cross
        // Foundry's authenticated endpoint and execute the deployed .NET host.
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(502, "hosted_agent_unavailable",
                $"Foundry hosted execution returned HTTP {(int)response.StatusCode}. No local authentication check was substituted.");
        }
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (result.TryGetProperty("code", out var error))
        {
            throw new ApiException(502, error.GetString() ?? "hosted_operation_failed",
                result.GetProperty("message").GetString() ?? "The hosted operation failed.");
        }
        return result;
    }
}
