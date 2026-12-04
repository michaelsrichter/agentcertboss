using System.IO.Compression;
using System.Text;
using CertificateAgent;

namespace CertificateAgent.Tests;

public sealed class TraceLinksTests
{
    private const string Workspace = "/subscriptions/fd38bfe4-1b60-405d-bff9-020f3ff54d88/resourceGroups/rg-demo/providers/Microsoft.OperationalInsights/workspaces/log-demo";

    [Fact]
    public void PortalLinksDecodeToTheActualTraceAndOptionalFlowSpan()
    {
        const string trace = "0123456789abcdef0123456789abcdef";
        const string span = "0123456789abcdef";
        var link = TraceLinks.AzureMonitor(Workspace, trace, span);
        Assert.StartsWith("https://portal.azure.com/#blade/", link);
        var encoded = link.Split("/q/")[1].Split("/timespan/")[0];
        using var compressed = new MemoryStream(Convert.FromBase64String(Uri.UnescapeDataString(encoded)));
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        var query = reader.ReadToEnd();
        Assert.Contains($"OperationId == '{trace}'", query);
        Assert.Contains($"Id == '{span}'", query);
        Assert.DoesNotContain("Id ==", Decode(TraceLinks.AzureMonitor(Workspace, trace)).Replace("OperationId ==", ""));
        Assert.Throws<InvalidOperationException>(() => TraceLinks.AzureMonitor(Workspace, "'| search *"));
        Assert.Throws<InvalidOperationException>(() => TraceLinks.AzureMonitor("https://evil.invalid", trace));
        const string tenant = "a695dc2e-a4da-48d4-98e6-a913170f30c0";
        var tenantLink = TraceLinks.AzureMonitor(Workspace, trace, span, tenant);
        Assert.StartsWith($"https://portal.azure.com/#@{tenant}/blade/", tenantLink);
        Assert.Equal(query, Decode(tenantLink));
        Assert.Throws<InvalidOperationException>(() => TraceLinks.AzureMonitor(Workspace, trace, span, "wrong-directory"));
    }

    [Theory]
    [InlineData("token", true)]
    [InlineData("mtls", false)]
    public void ASelectedSingleFlowCanCompleteWithoutClaimingTheOtherRan(string flow, bool isToken)
    {
        using var telemetry = new RequestTelemetry(false, "abc1234");
        using (var scope = telemetry.Start(flow))
        {
            Assert.Matches("^[a-f0-9]{16}$", scope.Flow(isToken, 200, TimeSpan.FromMilliseconds(20)));
            scope.MarkCompleted();
        }
        Assert.Equal(2, telemetry.Recent().Count);
        Assert.Equal("allowed", telemetry.Recent()[0].Outcome);
        Assert.Equal(isToken ? "entra_token" : "direct_mtls", telemetry.Recent()[0].Flow);
    }

    private static string Decode(string link)
    {
        using var compressed = new MemoryStream(Convert.FromBase64String(Uri.UnescapeDataString(link.Split("/q/")[1].Split("/timespan/")[0])));
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip);
        return reader.ReadToEnd();
    }
}
