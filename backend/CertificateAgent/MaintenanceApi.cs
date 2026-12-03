using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace CertificateAgent;

public sealed record PublicBinding(string CertificateId, string ThumbprintSha256, string AgentIdentityId, bool Active);

public static class MaintenanceApi
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static string BindingPath => Path.Combine(
        Environment.GetEnvironmentVariable("CERTAGENT_DATA_DIR") ?? Path.Combine(Path.GetTempPath(), "certificate-agent"),
        "public-bindings.json");

    public static void Map(WebApplication app, AgentOptions options)
    {
        app.MapGet("/maintenance/actions", (HttpContext context, string assetId) =>
        {
            RequireAsset(assetId);
            if (!MaintenanceAuthorization.HasRequiredIdentity(context.User, "Maintenance.Execute", "oid", options.AgentIdentityId))
            {
                throw new ApiException(403, "not_authorized", "This child identity does not have the maintenance permission.");
            }
            return Results.Ok(MaintenanceAuthorization.CreateResponse(assetId, "entra-token", TimeProvider.System));
        }).RequireAuthorization();

        app.MapPost("/internal/bindings", async (PublicBinding binding, HttpContext context) =>
        {
            // Only the hosted platform identity may write this public mapping.
            // A workload token with Maintenance.Execute cannot administer it.
            var hostId = Environment.GetEnvironmentVariable("CERTAGENT_HOST_PRINCIPAL_ID") ?? "";
            if (!MaintenanceAuthorization.HasRequiredIdentity(context.User, "AgentRuntime.Manage", "oid", hostId) ||
                binding.AgentIdentityId != options.AgentIdentityId ||
                !System.Text.RegularExpressions.Regex.IsMatch(binding.ThumbprintSha256, "^[A-Fa-f0-9]{64}$"))
            {
                throw new ApiException(403, "binding_not_authorized", "Only the configured hosted runtime can update this certificate binding.");
            }
            await Gate.WaitAsync(context.RequestAborted);
            try
            {
                var existing = await ReadBindingsAsync(context.RequestAborted);
                var updated = existing.Where(item => item.CertificateId != binding.CertificateId).Append(binding).ToArray();
                Directory.CreateDirectory(Path.GetDirectoryName(BindingPath)!);
                var temporary = BindingPath + ".tmp";
                await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(updated), context.RequestAborted);
                File.Move(temporary, BindingPath, true);
                return Results.Ok(new { saved = true });
            }
            finally { Gate.Release(); }
        }).RequireAuthorization();

        app.MapGet("/maintenance/actions-mtls", async (HttpContext context, string assetId, PkiClient pki) =>
        {
            RequireAsset(assetId);
            // App Service performs real network TLS, then overwrites the
            // certificate-forwarding header. Kestrel is not publicly exposed.
            // We independently check dates, CA trust and exact active mapping.
            var certificate = await context.Connection.GetClientCertificateAsync(context.RequestAborted) ??
                throw new ApiException(401, "client_certificate_required", "Present a client certificate during the TLS connection.");
            using var issuer = await pki.IssuerAsync(context.RequestAborted);
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(issuer);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            var usage = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().SingleOrDefault();
            var clientUsage = usage?.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == "1.3.6.1.5.5.7.3.2") == true;
            if (!chain.Build(certificate) || !clientUsage)
            {
                throw new ApiException(403, "certificate_untrusted", "The client certificate is expired, untrusted or not allowed for client authentication.");
            }
            var thumbprint = Convert.ToHexString(SHA256.HashData(certificate.RawData));
            var records = await pki.ListAsync(context.RequestAborted);
            var record = records.SingleOrDefault(item => item.ThumbprintSha256 == thumbprint &&
                item.Status is "issued" or "renewed" && item.NotBefore <= DateTimeOffset.UtcNow && item.NotAfter > DateTimeOffset.UtcNow);
            var bindings = await ReadBindingsAsync(context.RequestAborted);
            if (record is null || !bindings.Any(item => item.Active && item.CertificateId == record.CertificateId &&
                    item.ThumbprintSha256 == thumbprint && item.AgentIdentityId == options.AgentIdentityId))
            {
                throw new ApiException(403, "certificate_not_authorized", "This certificate has no active, verified mapping at this API.");
            }
            return Results.Ok(MaintenanceAuthorization.CreateResponse(assetId, "direct-mtls", TimeProvider.System));
        });
    }

    private static void RequireAsset(string asset)
    {
        if (!MaintenanceAuthorization.IsValidAssetId(asset))
        {
            throw new ApiException(400, "invalid_asset", "Use a synthetic device ID such as P-103.");
        }
    }

    private static async Task<PublicBinding[]> ReadBindingsAsync(CancellationToken ct) =>
        File.Exists(BindingPath)
            ? JsonSerializer.Deserialize<PublicBinding[]>(await File.ReadAllTextAsync(BindingPath, ct)) ??
                throw new InvalidDataException("The API's public certificate mappings are invalid.")
            : [];
}
