using System.Diagnostics;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using CertificateAgent;
using Azure.Core;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace CertificateAgent.Tests;

public sealed class RequestTelemetryTests
{
    [Fact]
    public void ExportsOnlyApprovedFactsAndKeepsBothFlowsOnOneTrace()
    {
        var exported = new ConcurrentQueue<Activity>();
        var expectedTrace = "";
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(RequestTelemetry.SourceName)
            .SetSampler(new AlwaysOnSampler())
            .AddProcessor(new SimpleActivityExportProcessor(new CaptureExporter(exported))).Build();
        using var telemetry = new RequestTelemetry(false, "abc1234");
        const string sentinel = "SYNTHETIC-CREDENTIAL-MUST-NOT-BE-LOGGED";
        using (var caller = new Activity("not-exported").Start())
        {
            caller.SetTag("Authorization", sentinel);
            caller.AddBaggage("password", sentinel);
            caller.TraceStateString = $"private={sentinel}";
            using (var request = telemetry.Start())
            {
                Assert.NotEqual(caller.TraceId.ToHexString(), request.TraceId);
                expectedTrace = request.TraceId;
                request.Flow(true, 200, TimeSpan.FromMilliseconds(35));
                request.Flow(false, 0, TimeSpan.FromMilliseconds(9));
                request.MarkCompleted();
            }
            Assert.Same(caller, Activity.Current);
        }
        var spans = exported.Where(span => span.TraceId.ToHexString() == expectedTrace).ToArray();
        Assert.Equal(3, spans.Length);
        Assert.Single(spans.Select(span => span.TraceId).Distinct());
        var permitted = new[] { "demo.event", "demo.flow", "demo.status_code", "demo.duration_ms",
            "demo.authz.outcome", "demo.release", "deployment.environment.name", "gen_ai.operation.name" };
        Assert.All(spans, span =>
        {
            Assert.All(span.TagObjects, tag => Assert.Contains(tag.Key, permitted));
            Assert.Empty(span.Events);
            Assert.Empty(span.Baggage);
            Assert.Null(span.TraceStateString);
            Assert.DoesNotContain(sentinel, JsonSerializer.Serialize(span.TagObjects));
        });
        Assert.Contains(spans, span => Equals(span.GetTagItem("demo.authz.outcome"), "no_http_response"));
        Assert.Contains(spans, span => Equals(span.GetTagItem("demo.authz.outcome"), "access_failed"));
        Assert.Equal(ActivityStatusCode.Error, spans[^1].Status);
        Assert.Equal(3, telemetry.Recent().Count);
        Assert.DoesNotContain(sentinel, JsonSerializer.Serialize(telemetry.Recent()));
    }

    [Fact]
    public void FailedRequestsAreRecordedWithoutExceptionTextAndLocalBufferIsBounded()
    {
        using var telemetry = new RequestTelemetry(false, "not-a-release-or-secret");
        using (var interrupted = telemetry.Start())
        {
            interrupted.Flow(true, 200, TimeSpan.FromMilliseconds(1));
            interrupted.Flow(false, 200, TimeSpan.FromMilliseconds(1));
        }
        Assert.Equal("request_failed", telemetry.Recent()[0].Outcome);
        for (var i = 0; i < 110; i++) { using var request = telemetry.Start(); }
        Assert.Equal("local", telemetry.Release);
        Assert.Equal(50, telemetry.Recent().Count);
        Assert.All(telemetry.Recent(), row => Assert.Equal("request_failed", row.Outcome));
    }

    [Fact]
    public async Task CloudReaderDistinguishesStoredRowsCachesQueriesAndRejectsCredentialFields()
    {
        using var telemetry = new RequestTelemetry(false, "abc1234");
        using var http = new HttpClient(new QueryHandler(_ => throw new InvalidOperationException()));
        var disabled = new MonitorReader(telemetry, http, Guid.NewGuid().ToString());
        Assert.Equal("monitor_not_enabled", (await Assert.ThrowsAsync<ApiException>(() =>
            disabled.ReadAsync(default))).Code);
        var safe = Parse("allowed");
        var row = Assert.Single(safe);
        Assert.Equal("entra_token", row.Flow);
        Assert.Equal(200, row.StatusCode);
        Assert.Equal("monitor_invalid_row", Assert.Throws<ApiException>(() => Parse("Bearer PRIVATE-CREDENTIAL")).Code);
        Assert.DoesNotContain("prompt", MonitorReader.Query);
        Assert.DoesNotContain("requestBody", MonitorReader.Query);
    }

    [Fact]
    public async Task EnabledReaderUsesManagedCredentialAndNeverReturnsRawAzureProperties()
    {
        using var telemetry = new RequestTelemetry(true, "abc1234",
            "InstrumentationKey=00000000-0000-0000-0000-000000000001;IngestionEndpoint=https://example.invalid",
            new FixedCredential());
        var count = 0;
        using var http = new HttpClient(new QueryHandler(request =>
        {
            count++;
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("monitor-test-token", request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(RowsJson("allowed"), Encoding.UTF8, "application/json")
            };
        }));
        var reader = new MonitorReader(telemetry, http, Guid.NewGuid().ToString(), new FixedCredential());
        var result = JsonSerializer.Serialize(await reader.ReadAsync(default));
        Assert.Contains("azure-monitor-query", result);
        Assert.DoesNotContain("monitor-test-token", result);
        Assert.DoesNotContain("PRIVATE-CREDENTIAL", result);
        _ = await reader.ReadAsync(default);
        Assert.Equal(1, count);
        using var deniedHttp = new HttpClient(new QueryHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)
        {
            Content = new StringContent("PRIVATE-CREDENTIAL")
        }));
        var deniedReader = new MonitorReader(telemetry, deniedHttp, Guid.NewGuid().ToString(), new FixedCredential());
        var error = await Assert.ThrowsAsync<ApiException>(() => deniedReader.ReadAsync(default));
        Assert.Equal("monitor_query_failed", error.Code);
        Assert.DoesNotContain("PRIVATE-CREDENTIAL", error.Message);
        var missing = new MonitorReader(telemetry, http, null, new FixedCredential());
        Assert.Equal("monitor_workspace_missing", (await Assert.ThrowsAsync<ApiException>(() =>
            missing.ReadAsync(default))).Code);
    }

    private static RequestLogRow[] Parse(string outcome)
    {
        using var json = JsonDocument.Parse(RowsJson(outcome));
        return MonitorReader.ParseRows(json.RootElement);
    }

    private static string RowsJson(string outcome) => JsonSerializer.Serialize(new
    {
        tables = new[] { new {
            columns = new[] { "time", "traceId", "step", "flow", "statusCode", "durationMs", "outcome", "release" }
                .Select(name => new { name }).ToArray(),
            rows = new[] { new object[] { "2026-12-03T10:00:00Z", "0123456789abcdef0123456789abcdef",
                "access_check", "entra_token", 200, 15.5, outcome, "abc1234" } },
            unapproved = "PRIVATE-CREDENTIAL"
        } }
    });

    private sealed class CaptureExporter(ConcurrentQueue<Activity> items) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var item in batch) { items.Enqueue(item); }
            return ExportResult.Success;
        }
    }

    private sealed class FixedCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("monitor-test-token", DateTimeOffset.UtcNow.AddMinutes(5));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class QueryHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
