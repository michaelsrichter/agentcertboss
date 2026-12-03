using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using Azure.Core;

namespace CertificateAgent;

public sealed class PkiClient(HttpClient client, AgentOptions options, TokenCredential credential)
{
    public async Task<PublicCertificate> EnrollAsync(
        CertificateRequest csr, string[] sans, string? previousId, CancellationToken cancellationToken)
    {
        // A signed CSR contains the public key, not the RSA private key. The CA
        // knows only a generic automation owner; Graph and Agent IDs stay here.
        var csrBase64 = Convert.ToBase64String(csr.CreateSigningRequest());
        var path = previousId is null ? "/v1/certificates/enroll/csr" :
            $"/v1/certificates/{Uri.EscapeDataString(previousId)}/renew";
        object body = previousId is null
            ? new
            {
                csrBase64,
                subject = csr.SubjectName.Name,
                san = sans,
                owner = new CertificateOwner("certificate-agent", "automation", "maintenance-workload"),
                policy = new { template = "ClientAuthentication", keyType = "RSA", keyLength = 2048, validityDays = 30, exportablePrivateKey = false },
                metadata = new { environment = "azure-demo", workloadType = "automation" }
            }
            : new { csrBase64, subject = csr.SubjectName.Name, san = sans, reason = "key_rotation" };
        return await SendAsync<PublicCertificate>(HttpMethod.Post, path, body, cancellationToken);
    }

    public Task<PublicCertificate> GetAsync(string id, CancellationToken ct) =>
        SendAsync<PublicCertificate>(HttpMethod.Get, $"/v1/certificates/{Uri.EscapeDataString(id)}", null, ct);

    public Task<PublicCertificate[]> ListAsync(CancellationToken ct) =>
        SendAsync<PublicCertificate[]>(HttpMethod.Get, "/v1/certificates", null, ct);

    public Task<PublicCertificate> RetireAsync(string id, CancellationToken ct) =>
        SendAsync<PublicCertificate>(HttpMethod.Post, $"/v1/certificates/{Uri.EscapeDataString(id)}/revoke",
            new { reason = "superseded" }, ct);

    public async Task<X509Certificate2> IssuerAsync(CancellationToken ct)
    {
        var issuer = await SendAsync<Issuer>(HttpMethod.Get, "/v1/issuer", null, ct);
        return X509Certificate2.CreateFromPem(issuer.CertificatePem);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        // The fixed origin and disabled redirects keep a service token from
        // being sent to a different host. Browser cookies are never used here.
        var token = await credential.GetTokenAsync(new TokenRequestContext([$"api://{options.PkiAudience}/.default"]), ct);
        using var request = new HttpRequestMessage(method, options.PkiUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        if (body is not null) { request.Content = JsonContent.Create(body); }
        using var response = await client.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(502, "pki_request_failed",
                $"The certificate service returned HTTP {(int)response.StatusCode}. Check its health and the Certificates.Manage role.");
        }
        return await response.Content.ReadFromJsonAsync<T>(ct) ??
            throw new ApiException(502, "pki_invalid_response", "The certificate service returned no public record.");
    }

    private sealed record Issuer(string CertificatePem);
}
