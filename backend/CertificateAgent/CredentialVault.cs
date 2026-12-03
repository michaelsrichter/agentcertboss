using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;

namespace CertificateAgent;

public sealed class CredentialVault(HttpClient client, AgentOptions options, TokenCredential credential)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static CredentialState Empty => new([], DateTimeOffset.UtcNow.ToString("yyyy-MM"), 0);

    public async Task<CredentialState> ReadAsync(CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, ct);
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) { return Empty; }
        RequireSuccess(response);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return JsonSerializer.Deserialize<CredentialState>(json.RootElement.GetProperty("value").GetString()!, Json) ??
            throw new ApiException(502, "credential_state_invalid", "The protected credential state could not be read.");
    }

    public async Task SaveAsync(CredentialState state, CancellationToken ct)
    {
        // Key Vault protects this agent-owned secret at rest. Each key is also
        // in a password-protected PFX. None of this payload goes to the CA,
        // model, browser, or telemetry. Keep this one-replica demo below 24 KB.
        var value = JsonSerializer.Serialize(state, Json);
        if (System.Text.Encoding.UTF8.GetByteCount(value) > 24_000)
        {
            throw new ApiException(409, "credential_state_full", "Archive old demo keys before adding another protected credential.");
        }
        using var request = await RequestAsync(HttpMethod.Put, ct);
        request.Content = JsonContent.Create(new { value, contentType = "application/json" });
        using var response = await client.SendAsync(request, ct);
        RequireSuccess(response);
    }

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, CancellationToken ct)
    {
        var token = await credential.GetTokenAsync(new TokenRequestContext(["https://vault.azure.net/.default"]), ct);
        var request = new HttpRequestMessage(method,
            $"{options.VaultUrl.TrimEnd('/')}/secrets/{Uri.EscapeDataString(options.StateSecret)}?api-version=7.4");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return request;
    }

    private static void RequireSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(502, "credential_vault_failed",
                $"The agent's protected storage returned HTTP {(int)response.StatusCode}. Check its exact-secret role and network access.");
        }
    }
}
