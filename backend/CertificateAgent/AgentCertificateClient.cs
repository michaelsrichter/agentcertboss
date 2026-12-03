using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Core;
using Azure.Identity;
using Microsoft.IdentityModel.Tokens;

namespace CertificateAgent;

public sealed class AgentCertificateClient(HttpClient client, AgentOptions options, TokenCredential? graphCredential = null)
{
    private readonly TokenCredential _graphCredential = graphCredential ??
        new DefaultAzureCredential();

    public async Task<object> DiagnoseGraphAsync(X509Certificate2 certificate, CancellationToken cancellationToken)
    {
        var management = await _graphCredential.GetTokenAsync(
            new TokenRequestContext(["https://graph.microsoft.com/.default"]), cancellationToken);
        var blueprint = await BlueprintTokenAsync(certificate, "https://graph.microsoft.com/.default", null, cancellationToken);
        var results = new List<object>();
        foreach (var (caller, bearer) in new[] { ("hosting-managed-identity", management.Token), ("blueprint-certificate", blueprint) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://graph.microsoft.com/v1.0/applications/{options.BlueprintObjectId}?$select=id");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var response = await client.SendAsync(request, cancellationToken);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
            string? errorCode = null;
            if (json.TryGetProperty("error", out var error) && error.TryGetProperty("code", out var code)) { errorCode = code.GetString(); }
            results.Add(new
            {
                caller,
                claimsDiagnostic = TokenPermissionDiagnostic(bearer),
                readOnlyGraphStatus = (int)response.StatusCode,
                errorCode,
                graphRequestId = response.Headers.TryGetValues("request-id", out var ids) ? ids.SingleOrDefault() : null
            });
        }
        return new { targetBlueprint = options.BlueprintId, operation = "read-only bearer acceptance probe; no certificate proof sent", results };
    }

    public async Task<string> AgentTokenAsync(X509Certificate2 certificate, CancellationToken cancellationToken)
    {
        // The parent blueprint trusts the public certificate. Only this process holds
        // its private key. T1 names the child, then T2 carries the child's API role.
        var exchange = await BlueprintTokenAsync(certificate, "api://AzureADTokenExchange/.default",
            options.AgentIdentityId, cancellationToken);
        return await TokenAsync(new Dictionary<string, string>
        {
            ["client_id"] = options.AgentIdentityId,
            ["scope"] = $"api://{options.ApiAudience}/.default",
            ["grant_type"] = "client_credentials",
            ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
            ["client_assertion"] = exchange
        }, cancellationToken);
    }

    public async Task<JsonElement> AddKeyAsync(X509Certificate2 signer, X509Certificate2 replacement,
        Guid keyId, CancellationToken cancellationToken)
    {
        _ = await AgentTokenAsync(signer, cancellationToken);
        var (snapshot, etag) = await ReadKeysAsync(cancellationToken);
        RequireSigner(snapshot, signer);
        var publicKey = Convert.ToBase64String(replacement.RawData);
        var matching = snapshot.Where(k => k.GetProperty("key").GetString() == publicKey).ToArray();
        if (matching.Length > 1) { throw CredentialConflict("The replacement public certificate occurs more than once in Graph."); }
        if (matching.Length == 1) { return matching[0]; }
        if (snapshot.Any(k => k.GetProperty("keyId").GetGuid() == keyId))
        {
            throw CredentialConflict("The proposed Graph key ID already belongs to a different public certificate.");
        }
        var added = JsonSerializer.SerializeToElement(PublicKey(replacement, keyId));
        await WriteKeysAsync([.. snapshot, added], etag, cancellationToken);
        return added;
    }

    public async Task RegisterInitialAsync(X509Certificate2 certificate, Guid keyId, CancellationToken ct)
    {
        // Initial enrollment has no earlier certificate to sign with. The host's
        // credential-only Graph permission authorizes this explicit bootstrap.
        // Read and preserve every other public key owned by the platform.
        var (snapshot, etag) = await ReadKeysAsync(ct);
        var bytes = Convert.ToBase64String(certificate.RawData);
        var existing = snapshot.Where(key => key.GetProperty("key").GetString() == bytes).ToArray();
        if (existing.Length == 1 && existing[0].GetProperty("keyId").GetGuid() == keyId) { return; }
        if (existing.Length > 0) { throw CredentialConflict("Reconcile the existing public certificate's exact Graph key ID before retrying."); }
        await WriteKeysAsync([.. snapshot, JsonSerializer.SerializeToElement(PublicKey(certificate, keyId))], etag, ct);
    }

    public async Task RemoveKeyAsync(X509Certificate2 signer, Guid keyId, CancellationToken cancellationToken)
    {
        _ = await AgentTokenAsync(signer, cancellationToken);
        var (snapshot, etag) = await ReadKeysAsync(cancellationToken);
        RequireSigner(snapshot, signer);
        var retiring = snapshot.Where(k => k.GetProperty("keyId").GetGuid() == keyId).ToArray();
        if (retiring.Length == 0) { return; }
        if (retiring.Length != 1 || retiring[0].GetProperty("key").GetString() == Convert.ToBase64String(signer.RawData))
        {
            throw CredentialConflict("Remove an unambiguous key using a different registered certificate.");
        }
        var remaining = snapshot.Where(k => k.GetProperty("keyId").GetGuid() != keyId).ToArray();
        if (remaining.Length == 0) { throw CredentialConflict("Refusing to remove the last Graph certificate."); }
        await WriteKeysAsync(remaining, etag, cancellationToken);
    }

    private async Task<(JsonElement[] Keys, string? ETag)> ReadKeysAsync(CancellationToken cancellationToken)
    {
        var response = await GraphAsync(HttpMethod.Get, "?$select=id,appId,keyCredentials", null, null, cancellationToken);
        if (!response.Body.TryGetProperty("@odata.type", out var type) ||
            type.GetString() != "#microsoft.graph.agentIdentityBlueprint" ||
            response.Body.GetProperty("id").GetString() != options.BlueprintObjectId ||
            response.Body.GetProperty("appId").GetString() != options.BlueprintId)
        {
            throw CredentialConflict("Graph did not confirm the configured specialized blueprint.");
        }
        var keys = response.Body.GetProperty("keyCredentials").EnumerateArray().Select(k => k.Clone()).ToArray();
        if (keys.Any(k => !k.TryGetProperty("key", out var key) || key.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(key.GetString())) ||
            keys.Select(k => k.GetProperty("keyId").GetGuid()).Distinct().Count() != keys.Length)
        {
            throw CredentialConflict("Graph did not return every unambiguous public key. Refusing to replace the collection.");
        }
        return (keys, response.ETag);
    }

    private static void RequireSigner(JsonElement[] keys, X509Certificate2 signer)
    {
        if (!keys.Any(k => k.GetProperty("key").GetString() == Convert.ToBase64String(signer.RawData)))
        {
            throw CredentialConflict("The authorization certificate is absent from the blueprint's public credentials.");
        }
    }

    private async Task WriteKeysAsync(JsonElement[] expected, string? etag, CancellationToken cancellationToken)
    {
        await GraphAsync(HttpMethod.Patch, "/microsoft.graph.agentIdentityBlueprint",
            new { keyCredentials = expected }, etag, cancellationToken);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var (confirmed, _) = await ReadKeysAsync(cancellationToken);
            if (confirmed.Length == expected.Length && expected.All(key =>
                    confirmed.Any(actual => actual.GetProperty("keyId").GetGuid() == key.GetProperty("keyId").GetGuid() &&
                        actual.GetProperty("key").GetString() == key.GetProperty("key").GetString() &&
                        actual.GetProperty("type").GetString() == key.GetProperty("type").GetString() &&
                        actual.GetProperty("usage").GetString() == key.GetProperty("usage").GetString())))
            {
                return;
            }
            if (attempt < 7) { await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken); }
        }
        throw CredentialConflict("Graph read-back did not converge to the expected public credentials. Reconcile concurrent changes before retrying; the write is not repeated automatically.");
    }

    private static ApiException CredentialConflict(string message) => new(409, "graph_credential_conflict", message);

    public static object PublicKey(X509Certificate2 certificate, Guid keyId) => new
    {
        keyId,
        type = "AsymmetricX509Cert",
        usage = "Verify",
        displayName = "AgentCertBoss certificate",
        key = Convert.ToBase64String(certificate.RawData),
        startDateTime = certificate.NotBefore.ToUniversalTime(),
        endDateTime = certificate.NotAfter.ToUniversalTime()
    };

    public string Assertion(X509Certificate2 certificate, string audience, string issuer)
    {
        var now = DateTime.UtcNow;
        var claims = new List<Claim> { new("jti", Guid.NewGuid().ToString()), new("sub", issuer) };
        var notBefore = now.AddSeconds(-30);
        var jwt = new JwtSecurityToken(issuer, audience, claims, notBefore, now.AddMinutes(5),
            new X509SigningCredentials(certificate));
        return new JwtSecurityTokenHandler().WriteToken(jwt);
    }

    private Task<string> BlueprintTokenAsync(X509Certificate2 certificate, string scope,
        string? agentId, CancellationToken cancellationToken)
    {
        // fmi_path selects a child Agent ID. A certificate subject or SAN is not
        // directory authorization and cannot replace this signed token exchange.
        var form = new Dictionary<string, string>
        {
            ["client_id"] = options.BlueprintId,
            ["scope"] = scope,
            ["grant_type"] = "client_credentials",
            ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
            ["client_assertion"] = Assertion(certificate, TokenEndpoint, options.BlueprintId)
        };
        if (agentId is not null) { form["fmi_path"] = agentId; }
        return TokenAsync(form, cancellationToken);
    }

    private string TokenEndpoint => $"https://login.microsoftonline.com/{options.TenantId}/oauth2/v2.0/token";

    private async Task<string> TokenAsync(Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        using var response = await client.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), cancellationToken);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (!response.IsSuccessStatusCode)
        {
            var code = json.RootElement.TryGetProperty("error", out var error) ? error.GetString() : "unknown";
            var aadCode = json.RootElement.TryGetProperty("error_codes", out var codes) ? codes.ToString() : "";
            throw new ApiException(502, "entra_token_denied",
                $"Entra denied certificate authentication ({code}; {aadCode}). Check blueprint key registration, permissions, and propagation.",
                (int)response.StatusCode);
        }
        return json.RootElement.GetProperty("access_token").GetString()
            ?? throw new ApiException(502, "invalid_token_response", "Entra did not return an access token.");
    }

    private async Task<(JsonElement Body, string? ETag)> GraphAsync(HttpMethod method, string suffix, object? body,
        string? etag, CancellationToken cancellationToken)
    {
        var token = await _graphCredential.GetTokenAsync(
            new TokenRequestContext(["https://graph.microsoft.com/.default"]), cancellationToken);
        using var request = new HttpRequestMessage(method,
            $"https://graph.microsoft.com/v1.0/applications/{options.BlueprintObjectId}{suffix}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        if (body is not null) { request.Content = JsonContent.Create(body); }
        if (etag is not null) { request.Headers.TryAddWithoutValidation("If-Match", etag); }
        using var response = await client.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            string? code = null;
            string? detailMessage = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                using var error = JsonDocument.Parse(text);
                if (error.RootElement.TryGetProperty("error", out var detail) &&
                    detail.TryGetProperty("code", out var value))
                {
                    code = value.GetString();
                    if (detail.TryGetProperty("message", out var message))
                    {
                        detailMessage = Regex.Replace(message.GetString() ?? "", @"[A-Za-z0-9_-]{20,}(?:\.[A-Za-z0-9_-]+){2}", "[redacted JWT]",
                            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                        detailMessage = detailMessage[..Math.Min(detailMessage.Length, 500)];
                    }
                }
            }
            throw new ApiException(502, "graph_credential_failed",
                $"Graph credential {method} failed (HTTP {(int)response.StatusCode}; {code}). {detailMessage} {TokenPermissionDiagnostic(token.Token)} Check the hosting identity's AgentIdentityBlueprint.AddRemoveCreds.All permission. The persisted credential requires reconciliation.");
        }
        var result = string.IsNullOrWhiteSpace(text)
            ? JsonSerializer.SerializeToElement(new { completed = true })
            : JsonSerializer.Deserialize<JsonElement>(text);
        return (result, response.Headers.ETag?.ToString());
    }

    private static string TokenPermissionDiagnostic(string token)
    {
        var handler = new JwtSecurityTokenHandler();
        if (!handler.CanReadToken(token)) { return "Graph bearer format is opaque; no token content is exposed."; }
        var jwt = handler.ReadJwtToken(token);
        var hasPermission = jwt.Claims.Any(c => c.Type == "roles" && c.Value == "AgentIdentityBlueprint.AddRemoveCreds.All");
        var graphAudience = jwt.Audiences.Any(a => a is "https://graph.microsoft.com" or "00000003-0000-0000-c000-000000000000");
        return $"Graph bearer diagnostics (not authorization): expected audience={graphAudience}; required permission={hasPermission}.";
    }
}
