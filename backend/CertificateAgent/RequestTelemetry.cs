using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace CertificateAgent;

public sealed record RequestLogRow(
    DateTimeOffset Time, string TraceId, string Step, string Flow,
    int StatusCode, double DurationMs, string Outcome, string Release);

public sealed class RequestTelemetry : IDisposable
{
    public const string SourceName = "CertificateAgent.SafeRequests";
    public const string ServiceName = "certificate-agent-runtime";
    public static readonly string[] SavedFields =
        ["time", "traceId", "step", "flow", "statusCode", "durationMs", "outcome", "release"];
    private readonly ActivitySource _source = new(SourceName);
    private readonly ConcurrentQueue<RequestLogRow> _recent = new();
    private readonly TracerProvider? _provider;
    public bool Enabled { get; }
    public string Release { get; }

    public RequestTelemetry(bool enabled, string release, string? connectionString = null, TokenCredential? credential = null)
    {
        Enabled = enabled;
        Release = System.Text.RegularExpressions.Regex.IsMatch(release, "^[a-f0-9]{7,64}$") ? release : "local";
        var builder = Sdk.CreateTracerProviderBuilder()
            .SetResourceBuilder(ResourceBuilder.CreateEmpty().AddService(ServiceName, serviceVersion: Release))
            .SetSampler(new AlwaysOnSampler())
            .AddSource(SourceName);
        if (enabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
            ArgumentNullException.ThrowIfNull(credential);
            builder.AddAzureMonitorTraceExporter(options =>
                {
                    options.ConnectionString = connectionString;
                    options.Credential = credential;
                    options.SamplingRatio = 1;
                    options.DisableOfflineStorage = true;
                });
        }
        _provider = builder.Build();
    }

    public static RequestTelemetry FromEnvironment(string webRoot)
    {
        var enabled = Environment.GetEnvironmentVariable("CERT_MONITOR_ENABLED") == "1" &&
            Environment.GetEnvironmentVariable("FAKE_AI") != "1";
        var buildPath = Path.Combine(webRoot, "build.json");
        var release = "local";
        if (File.Exists(buildPath))
        {
            using var build = JsonDocument.Parse(File.ReadAllText(buildPath));
            if (build.RootElement.TryGetProperty("sourceCommit", out var value)) { release = value.GetString() ?? "local"; }
        }
        TokenCredential? credential = enabled ? CreateCredential() : null;
        return new RequestTelemetry(enabled, release,
            Environment.GetEnvironmentVariable("CERTAGENT_MONITOR_CONNECTION_STRING") ??
                Environment.GetEnvironmentVariable("APPLICATIONINSIGHTS_CONNECTION_STRING"), credential);
    }

    public static TokenCredential CreateCredential() => new DefaultAzureCredential();

    public RequestLogScope Start(string flow = "both")
    {
        var caller = Activity.Current;
        Activity? activity = null;
        try
        {
            // Inbound trace state and baggage are caller-controlled, so start a fresh log context.
            Activity.Current = null;
            activity = _source.StartActivity("invoke_agent", ActivityKind.Internal);
            return new RequestLogScope(this, activity, activity?.TraceId ?? ActivityTraceId.CreateRandom(), caller, flow);
        }
        finally
        {
            if (activity is null) { Activity.Current = caller; }
        }
    }

    public IReadOnlyList<RequestLogRow> Recent() => _recent.Reverse().Take(50).ToArray();

    internal string RecordFlow(ActivityTraceId traceId, bool tokenFlow, int statusCode, TimeSpan duration)
    {
        using var span = _source.StartActivity("certificate_flow", ActivityKind.Internal,
            Activity.Current?.Context ?? default, startTime: DateTimeOffset.UtcNow - duration);
        Write(span, traceId, "access_check", tokenFlow ? "entra_token" : "direct_mtls", statusCode, duration,
            Outcome(statusCode));
        return span?.SpanId.ToHexString() ?? throw new InvalidOperationException("The request trace listener is not running.");
    }

    internal void Complete(Activity? activity, ActivityTraceId traceId, TimeSpan duration,
        int? tokenStatus, int? mtlsStatus, string flow)
    {
        var missing = flow != "mtls" && tokenStatus is null || flow != "token" && mtlsStatus is null;
        var allowed = (flow == "mtls" || tokenStatus is >= 200 and < 300) &&
            (flow == "token" || mtlsStatus is >= 200 and < 300);
        var outcome = missing ? "request_failed" : allowed ? "allowed" : "access_failed";
        Write(activity, traceId, "agent_request", flow switch { "token" => "entra_token", "mtls" => "direct_mtls", _ => "both" }, 0, duration, outcome);
    }

    private static string Outcome(int statusCode) => statusCode switch
    {
        >= 200 and < 300 => "allowed",
        401 or 403 => "denied",
        0 => "no_http_response",
        _ => "failed"
    };

    private void Write(Activity? activity, ActivityTraceId traceId, string step, string flow,
        int statusCode, TimeSpan duration, string outcome)
    {
        var row = new RequestLogRow(DateTimeOffset.UtcNow, traceId.ToHexString(), step, flow,
            statusCode, Math.Round(duration.TotalMilliseconds, 2), outcome, Release);
        _recent.Enqueue(row);
        while (_recent.Count > 100) { _recent.TryDequeue(out _); }
        activity?.SetTag("demo.event", step);
        activity?.SetTag("demo.flow", flow);
        activity?.SetTag("demo.status_code", statusCode);
        activity?.SetTag("demo.duration_ms", row.DurationMs);
        activity?.SetTag("demo.authz.outcome", outcome);
        activity?.SetTag("demo.release", Release);
        activity?.SetTag("deployment.environment.name", Enabled ? "personal-demo" : "local");
        activity?.SetTag("gen_ai.operation.name", step == "agent_request" ? "invoke_agent" : "execute_tool");
        if (outcome != "allowed") { activity?.SetStatus(ActivityStatusCode.Error); }
    }

    public void Dispose()
    {
        _provider?.Dispose();
        _source.Dispose();
    }
}

public sealed class RequestLogScope(
    RequestTelemetry owner, Activity? activity, ActivityTraceId traceId, Activity? caller, string flow) : IDisposable
{
    private readonly long _started = Stopwatch.GetTimestamp();
    private int? _tokenStatus;
    private int? _mtlsStatus;
    private bool _completed;
    public string TraceId => traceId.ToHexString();

    public void MarkCompleted() => _completed = true;

    public string Flow(bool tokenFlow, int statusCode, TimeSpan duration)
    {
        if (tokenFlow) { _tokenStatus = statusCode; } else { _mtlsStatus = statusCode; }
        return owner.RecordFlow(traceId, tokenFlow, statusCode, duration);
    }

    public void Dispose()
    {
        owner.Complete(activity, traceId, Stopwatch.GetElapsedTime(_started),
            _completed ? _tokenStatus : null, _completed ? _mtlsStatus : null, flow);
        activity?.Dispose();
        Activity.Current = caller;
    }
}
