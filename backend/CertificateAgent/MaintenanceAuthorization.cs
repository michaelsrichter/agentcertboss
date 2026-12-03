using System.Security.Claims;
using System.Text.RegularExpressions;

namespace CertificateAgent;

public static partial class MaintenanceAuthorization
{
    [GeneratedRegex("^[A-Z]-[0-9]{1,8}$", RegexOptions.CultureInvariant)]
    private static partial Regex AssetIdPattern();

    public static bool HasRequiredIdentity(
        ClaimsPrincipal principal,
        string requiredRole,
        string identityClaim,
        string allowedIdentityId)
    {
        var hasRole = principal.Claims.Any(claim =>
            claim.Type == "roles" && claim.Value == requiredRole);
        var hasIdentity = principal.Claims.Any(claim =>
            claim.Type == identityClaim && claim.Value == allowedIdentityId);
        return principal.Identity?.IsAuthenticated == true && hasRole && hasIdentity;
    }

    public static bool IsValidAssetId(string assetId) => AssetIdPattern().IsMatch(assetId);

    public static MaintenanceResponse CreateResponse(
        string assetId,
        string authenticationMode,
        TimeProvider timeProvider)
    {
        var start = timeProvider.GetUtcNow().AddHours(24);
        return new MaintenanceResponse(assetId, true, start, start.AddHours(2), "calibration_check",
            authenticationMode == "entra-token"
                ? "Maintenance.Execute app role and configured agent identity"
                : "Trusted client certificate, active inventory record, and allowed identity mapping",
            authenticationMode == "entra-token"
                ? "Microsoft Entra access token; certificate acquisition is verified separately"
                : "Local certificate identity mapping; no Entra token or live directory lookup on this mTLS request",
            authenticationMode);
    }
}
