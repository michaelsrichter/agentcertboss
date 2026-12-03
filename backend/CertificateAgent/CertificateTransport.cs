using System.Security.Cryptography.X509Certificates;

namespace CertificateAgent;

public interface ICertificateTransport
{
    Task<(int Status, string Body)> CallAsync(X509Certificate2 certificate, string asset, CancellationToken ct);
}

public sealed class CertificateTransport(AgentOptions options) : ICertificateTransport
{
    public async Task<(int Status, string Body)> CallAsync(X509Certificate2 certificate, string asset, CancellationToken ct)
    {
        // A real TLS handshake proves ownership of this private key to the
        // remote API. Do not send a PEM or a made-up certificate HTTP header.
        // Normal platform server-certificate and hostname checks stay enabled.
        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        handler.ClientCertificates.Add(certificate);
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        using var response = await client.GetAsync(
            $"{options.MaintenanceUrl}/maintenance/actions-mtls?assetId={Uri.EscapeDataString(asset)}", ct);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(ct));
    }
}
