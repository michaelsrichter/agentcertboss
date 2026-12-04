using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace CertificateAgent;

public static class TraceLinks
{
    public static string AzureMonitor(string workspaceResourceId, string traceId, string? spanId = null, string? tenantId = null)
    {
        if (!Regex.IsMatch(traceId, "^[a-f0-9]{32}$") ||
            spanId is not null && !Regex.IsMatch(spanId, "^[a-f0-9]{16}$") ||
            tenantId is not null && !Guid.TryParse(tenantId, out _) ||
            !Regex.IsMatch(workspaceResourceId,
                "^/subscriptions/[a-fA-F0-9-]{36}/resourceGroups/[a-zA-Z0-9_.()-]+/providers/Microsoft.OperationalInsights/workspaces/[a-zA-Z0-9-]+$",
                RegexOptions.IgnoreCase))
        {
            throw new InvalidOperationException("A verified workspace address and real OpenTelemetry trace IDs are required.");
        }
        // Azure's shared-query blade expects gzip -> Base64 -> URL encoding.
        // IDs come from live spans, never from a model answer or sample fixture.
        var query = $"AppDependencies | where OperationId == '{traceId}'" +
            (spanId is null ? "" : $" | where Id == '{spanId}'") +
            " | project TimeGenerated, OperationId, Id, ParentId, Name, DurationMs, Success, Properties | order by TimeGenerated asc";
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(Encoding.UTF8.GetBytes(query));
        }
        // The directory hint avoids opening the personal workspace under an
        // unrelated corporate Azure portal tenant. It grants no read access.
        var directory = tenantId is null ? "" : $"@{tenantId}/";
        return "https://portal.azure.com/#" + directory + "blade/Microsoft_Azure_Monitoring_Logs/LogsBlade/resourceId/" +
            Uri.EscapeDataString(workspaceResourceId) + "/source/LogsBlade.AnalyticsShareLinkToQuery/q/" +
            Uri.EscapeDataString(Convert.ToBase64String(output.ToArray())) + "/timespan/P1D";
    }
}
