using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;

namespace CertificateAgent;

public sealed class MonitorReader(RequestTelemetry telemetry, HttpClient client, string? workspaceId,
    TokenCredential? credential = null)
{
    public const string Query = """
        AppDependencies
        | where TimeGenerated > ago(24h) and AppRoleName == "certificate-agent-runtime"
        | where tostring(Properties["demo.event"]) in ("agent_request", "access_check")
        | project ['time']=TimeGenerated, traceId=OperationId,
            step=tostring(Properties["demo.event"]), flow=tostring(Properties["demo.flow"]),
            statusCode=toint(Properties["demo.status_code"]),
            durationMs=todouble(Properties["demo.duration_ms"]),
            outcome=tostring(Properties["demo.authz.outcome"]),
            release=tostring(Properties["demo.release"])
        | top 50 by ['time'] desc
        """;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly TokenCredential? _credential = telemetry.Enabled ? credential ?? RequestTelemetry.CreateCredential() : null;
    private RequestLogRow[]? _cached;
    private DateTimeOffset _readAt;

    public object Status() => new
    {
        enabled = telemetry.Enabled,
        destination = "Azure Monitor / Application Insights",
        savedFields = RequestTelemetry.SavedFields,
        excluded = new[] { "passwords", "private keys", "certificates", "access tokens", "signed assertions",
            "request headers and bodies", "prompts and answers", "raw error messages", "agent and blueprint IDs" },
        recentLocalEvents = telemetry.Recent(),
        localEventsAreIngestionProof = false,
        release = telemetry.Release
    };

    public async Task<object> ReadAsync(CancellationToken cancellationToken)
    {
        if (!telemetry.Enabled)
        {
            throw new ApiException(503, "monitor_not_enabled", "Azure request logs are not enabled in this environment.");
        }
        if (!Guid.TryParse(workspaceId, out _))
        {
            throw new ApiException(503, "monitor_workspace_missing", "Set the Azure Monitor workspace before reading cloud logs.");
        }
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cached is null || DateTimeOffset.UtcNow - _readAt >= TimeSpan.FromSeconds(30))
            {
                var token = await _credential!.GetTokenAsync(
                    new TokenRequestContext(["https://api.loganalytics.io/.default"]), cancellationToken);
                using var request = new HttpRequestMessage(HttpMethod.Post,
                    $"https://api.loganalytics.azure.com/v1/workspaces/{workspaceId}/query");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
                request.Content = JsonContent.Create(new { query = Query, timespan = "P1D" });
                using var response = await client.SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    throw new ApiException(502, "monitor_query_failed",
                        $"Azure Monitor returned HTTP {(int)response.StatusCode}. Check query setup, workspace access, the hosting identity's Log Analytics Reader role, and service health.");
                }
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
                if (json.RootElement.TryGetProperty("error", out _))
                {
                    throw new ApiException(502, "monitor_partial_query", "Azure Monitor did not return a complete query result. No cloud rows are shown.");
                }
                _cached = ParseRows(json.RootElement);
                _readAt = DateTimeOffset.UtcNow;
            }
            return new
            {
                source = "azure-monitor-query",
                queriedAt = _readAt,
                window = "last 24 hours; latest 50 rows",
                ingestionDelay = "New logs can take several minutes to appear.",
                rows = _cached
            };
        }
        finally { _gate.Release(); }
    }

    public static RequestLogRow[] ParseRows(JsonElement result)
    {
        var table = result.GetProperty("tables")[0];
        var columns = table.GetProperty("columns").EnumerateArray()
            .Select((column, index) => (Name: column.GetProperty("name").GetString()!, Index: index))
            .ToDictionary(item => item.Name, item => item.Index, StringComparer.Ordinal);
        return table.GetProperty("rows").EnumerateArray().Take(50).Select(row =>
        {
            string Text(string name) => row[columns[name]].GetString() ?? "";
            var traceId = Text("traceId");
            var step = Text("step");
            var flow = Text("flow");
            var outcome = Text("outcome");
            var release = Text("release");
            var statusCode = row[columns["statusCode"]].GetInt32();
            var durationMs = row[columns["durationMs"]].GetDouble();
            if (!System.Text.RegularExpressions.Regex.IsMatch(traceId, "^[a-f0-9]{32}$") ||
                step is not ("agent_request" or "access_check") ||
                flow is not ("both" or "entra_token" or "direct_mtls") ||
                outcome is not ("allowed" or "denied" or "no_http_response" or "failed" or "request_failed" or "access_failed") ||
                !(release == "local" || System.Text.RegularExpressions.Regex.IsMatch(release, "^[a-f0-9]{7,64}$")) ||
                statusCode is < 0 or > 599 || !double.IsFinite(durationMs) || durationMs < 0)
            {
                throw new ApiException(502, "monitor_invalid_row", "Azure Monitor returned an unexpected field. No unapproved log content is shown.");
            }
            return new RequestLogRow(DateTimeOffset.Parse(Text("time"),
                System.Globalization.CultureInfo.InvariantCulture), traceId, step, flow, statusCode, durationMs, outcome, release);
        }).ToArray();
    }
}
