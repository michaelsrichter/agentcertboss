using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using AgentCertBoss.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var timeProvider = TimeProvider.System;
var dataDirectory = Environment.GetEnvironmentVariable("CERT_DATA_DIR");
if (string.IsNullOrWhiteSpace(dataDirectory))
{
    dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AgentCertBoss");
}

var caPassword = Environment.GetEnvironmentVariable("CERT_CA_PASSWORD")
    ?? throw new InvalidOperationException("Set CERT_CA_PASSWORD before starting the local certificate service.");
if (caPassword.StartsWith("@Microsoft.KeyVault(", StringComparison.Ordinal))
{
    throw new InvalidOperationException("The Key Vault password reference is unresolved. Fix managed identity access before starting the certificate authority.");
}
var authority = new CertificateAuthority(dataDirectory, caPassword, timeProvider);
var serverCertificate = authority.GetServerCertificate();
var storePath = Path.Combine(dataDirectory, "inventory.json");
var listenAddress = IPAddress.Parse(
    Environment.GetEnvironmentVariable("CERT_LISTEN_ADDRESS") ?? IPAddress.Loopback.ToString());
var httpPort = GetPort("CERT_HTTP_PORT", 8088);
var mtlsPort = GetPort("CERT_MTLS_PORT", 8443);
var demoEnabled = Environment.GetEnvironmentVariable("CERT_DEMO_ENABLED") == "1";
var accessMode = Environment.GetEnvironmentVariable("CERT_ACCESS_MODE") ?? "local";
if (accessMode is not ("local" or "shared-password"))
{
    throw new InvalidOperationException("CERT_ACCESS_MODE must be local or shared-password.");
}
var sharedAccess = accessMode == "shared-password"
    ? new SharedPasswordAccess(Environment.GetEnvironmentVariable("CERT_SHARED_PASSWORD") ?? "")
    : null;
if (!IPAddress.IsLoopback(listenAddress) &&
    (sharedAccess is null ||
     string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"))))
{
    throw new InvalidOperationException("Remote HTTP requires shared-password access on App Service. Keep CERT_LISTEN_ADDRESS on loopback for local use.");
}
sharedAccess?.Configure(builder, dataDirectory);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 64 * 1024;
    options.Listen(listenAddress, httpPort);
    options.Listen(IPAddress.Loopback, mtlsPort, endpoint =>
    {
        endpoint.UseHttps(https =>
        {
            https.ServerCertificate = serverCertificate;
            https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
            https.ClientCertificateValidation = (certificate, _, _) =>
                certificate is not null && authority.ValidateClientCertificate(certificate);
        });
    });
});

builder.Services.AddSingleton(timeProvider);
builder.Services.AddSingleton(authority);
builder.Services.AddSingleton<ICertificateStore>(_ => new JsonCertificateStore(storePath));
builder.Services.AddSingleton<CertificateService>();
builder.Services.AddSingleton(new DemoRuntimeOptions(demoEnabled, mtlsPort));
builder.Services.AddSingleton<DemoRuntime>();
var foundryOptions = FoundryOptions.FromEnvironment(dataDirectory, caPassword, httpPort, mtlsPort);
builder.Services.AddSingleton(foundryOptions);
builder.Services.AddSingleton(_ => new AgentCertificateClient(
    new HttpClient { Timeout = TimeSpan.FromSeconds(45) }, foundryOptions));
builder.Services.AddSingleton(_ => new FoundryAgentClient(
    new HttpClient { Timeout = TimeSpan.FromSeconds(90) }, foundryOptions));
builder.Services.AddSingleton<FoundryRuntime>();
builder.Services.AddSingleton(_ => RequestTelemetry.FromEnvironment(
    builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot")));
builder.Services.AddSingleton(services => new MonitorReader(
    services.GetRequiredService<RequestTelemetry>(), new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
    Environment.GetEnvironmentVariable("CERT_MONITOR_WORKSPACE_ID")));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("login", limiter =>
    {
        // A host-wide limit cannot be bypassed by forging proxy IP headers.
        limiter.PermitLimit = 10;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
    });
    options.AddPolicy("api", context =>
    {
        var key = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 60,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    });
});
builder.Services.AddAuthorization();
var authentication = builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme);

var tenantId = Environment.GetEnvironmentVariable("ENTRA_TENANT_ID");
var apiAudience = Environment.GetEnvironmentVariable("ENTRA_API_AUDIENCE");
var allowedAgentId = Environment.GetEnvironmentVariable("ENTRA_ALLOWED_AGENT_ID");
var agentIdClaim = Environment.GetEnvironmentVariable("ENTRA_AGENT_ID_CLAIM") ?? "oid";
var mtlsAllowedAgentId = Environment.GetEnvironmentVariable("MTLS_ALLOWED_AGENT_ID");
var mtlsAllowedBlueprintId = Environment.GetEnvironmentVariable("MTLS_ALLOWED_BLUEPRINT_ID");
var mtlsAllowedThumbprint = Environment.GetEnvironmentVariable("MTLS_ALLOWED_CERT_THUMBPRINT");
var mtlsAuthConfigured =
    !string.IsNullOrWhiteSpace(mtlsAllowedAgentId) &&
    !string.IsNullOrWhiteSpace(mtlsAllowedBlueprintId) &&
    !string.IsNullOrWhiteSpace(mtlsAllowedThumbprint);
var tokenAuthConfigured =
    Guid.TryParse(tenantId, out _) &&
    !string.IsNullOrWhiteSpace(apiAudience) &&
    !string.IsNullOrWhiteSpace(allowedAgentId);

if (tokenAuthConfigured)
{
    authentication.AddJwtBearer(options =>
    {
        options.Authority = $"https://login.microsoftonline.com/{tenantId}/v2.0";
        options.Audience = apiAudience;
        options.MapInboundClaims = false;
        options.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                context.HandleResponse();
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(
                    new ApiError("unauthenticated", "A valid Entra access token is required.",
                        context.HttpContext.TraceIdentifier),
                    context.HttpContext.RequestAborted);
            },
            OnForbidden = async context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(
                    new ApiError("not_authorized", "The token does not have access to this maintenance API.",
                        context.HttpContext.TraceIdentifier),
                    context.HttpContext.RequestAborted);
            }
        };
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RoleClaimType = "roles",
            ClockSkew = TimeSpan.FromMinutes(2)
        };
    });
}

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    context.Response.Headers.CacheControl = "no-store";
    if (context.Request.Method is not ("GET" or "HEAD") &&
        (context.Request.Headers["Sec-Fetch-Site"] == "cross-site" ||
         (context.Request.Headers.Origin.Count > 0 &&
          (!Uri.TryCreate(context.Request.Headers.Origin.ToString(), UriKind.Absolute, out var origin) ||
           !string.Equals(origin.Authority, context.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new ApiError("cross_origin_denied",
            "Use this app's own page to change certificates.", context.TraceIdentifier));
        return;
    }
    try
    {
        await next();
    }
    catch (ApiException exception)
    {
        app.Logger.LogWarning("API operation failed: {Code}; correlation {CorrelationId}.", exception.Code, context.TraceIdentifier);
        var correlationId = context.TraceIdentifier;
        context.Response.StatusCode = exception.StatusCode;
        await context.Response.WriteAsJsonAsync(
            new ApiError(exception.Code, exception.Message, correlationId),
            context.RequestAborted);
    }
    catch (HttpRequestException exception)
    {
        app.Logger.LogError(exception, "An upstream service connection failed; correlation {CorrelationId}.", context.TraceIdentifier);
        context.Response.StatusCode = 502;
        await context.Response.WriteAsJsonAsync(new ApiError("upstream_connection_failed",
            "A required service connection failed. Check service health and retry.", context.TraceIdentifier));
    }
    catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
    {
        app.Logger.LogWarning("Upstream operation timed out; correlation {CorrelationId}.", context.TraceIdentifier);
        context.Response.StatusCode = 504;
        await context.Response.WriteAsJsonAsync(new ApiError("upstream_timeout",
            "A required service timed out. Check the credential status before retrying a change.", context.TraceIdentifier));
    }
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
sharedAccess?.Use(app, mtlsPort);
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/v1/demo/status", async (DemoRuntime runtime, CancellationToken cancellationToken) =>
    Results.Ok(new
    {
        enabled = demoEnabled,
        mode = "synthetic-agent-real-mtls",
        entraRegistration = "not-verified",
        patternAConfigured = tokenAuthConfigured,
        credentialIds = await runtime.CredentialIdsAsync(cancellationToken)
    })).RequireRateLimiting("api");
app.MapPost("/v1/demo/enroll", async (DemoRuntime runtime, CancellationToken cancellationToken) =>
    Results.Ok(await runtime.IssueAsync(null, cancellationToken))).RequireRateLimiting("api");
app.MapPost("/v1/demo/{certificateId}/renew", async (
    string certificateId, DemoRuntime runtime, CancellationToken cancellationToken) =>
    Results.Ok(await runtime.IssueAsync(certificateId, cancellationToken))).RequireRateLimiting("api");
app.MapPost("/v1/demo/call", async (
    DemoCallRequest request, DemoRuntime runtime, CancellationToken cancellationToken) =>
    Results.Ok(await runtime.CallAsync(request, cancellationToken))).RequireRateLimiting("api");
app.MapPost("/v1/demo/reset", async (DemoRuntime runtime, CancellationToken cancellationToken) =>
{
    await runtime.ResetAsync(cancellationToken);
    return Results.Ok(new { reset = true });
}).RequireRateLimiting("api");

app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
    .RequireRateLimiting("api");
foreach (var page in new[] { "/agent", "/foundry", "/monitor", "/about", "/status", "/reference" })
{
    app.MapFallbackToFile(page, "index.html");
}
if (sharedAccess is null)
{
    app.MapGet("/logout", () => Results.Redirect("/"));
}

app.MapPost("/v1/certificates/enroll/csr", async (
        CsrEnrollmentRequest request,
        CertificateService service,
        CancellationToken cancellationToken) =>
        Results.Ok(await service.EnrollAsync(request, cancellationToken)))
    .RequireRateLimiting("api");

app.MapGet("/v1/monitor/status", (MonitorReader reader) => Results.Ok(reader.Status()))
    .RequireRateLimiting("api");
app.MapGet("/v1/monitor/logs", async (MonitorReader reader, CancellationToken cancellationToken) =>
    Results.Ok(await reader.ReadAsync(cancellationToken))).RequireRateLimiting("api");

app.MapGet("/v1/certificates", async (
        string? agentIdentityId,
        string? blueprintId,
        string? status,
        CertificateService service,
        CancellationToken cancellationToken) =>
    {
        if (status is not null &&
            status is not ("issued" or "renewed" or "revoked" or "retired" or "expired"))
        {
            throw new ApiException(400, "invalid_status", "Use a supported certificate status.");
        }

        return Results.Ok(await service.ListAsync(
            agentIdentityId, blueprintId, status, cancellationToken));
    })
    .RequireRateLimiting("api");

app.MapGet("/v1/certificates/{certificateId}", async (
        string certificateId,
        CertificateService service,
        CancellationToken cancellationToken) =>
        Results.Ok(await service.GetAsync(certificateId, cancellationToken)))
    .RequireRateLimiting("api");

app.MapPost("/v1/certificates/{certificateId}/download", async (
        string certificateId,
        CertificateDownloadRequest? request,
        CertificateService service,
        CancellationToken cancellationToken) =>
        Results.Ok(await service.DownloadAsync(
            certificateId,
            request?.Format ?? "pem",
            request?.IncludeChain ?? true,
            cancellationToken)))
    .RequireRateLimiting("api");

app.MapPost("/v1/certificates/{certificateId}/renew", async (
        string certificateId,
        CsrRenewalRequest request,
        CertificateService service,
        FoundryRuntime foundry,
        CancellationToken cancellationToken) =>
    {
        if (foundry.Owns(certificateId))
        {
            throw new ApiException(409, "use_foundry_rotation", "Use the Foundry rotation route so Graph registration and private-key storage stay consistent.");
        }
        return Results.Ok(await service.RenewAsync(certificateId, request, cancellationToken));
    })
    .RequireRateLimiting("api");

app.MapPost("/v1/certificates/{certificateId}/revoke", async (
        string certificateId,
        RevokeCertificateRequest request,
        CertificateService service,
        FoundryRuntime foundry,
        CancellationToken cancellationToken) =>
        Results.Ok(foundry.Owns(certificateId)
            ? await foundry.RetireAsync(certificateId, request, cancellationToken)
            : await service.RevokeAsync(certificateId, request, cancellationToken)))
    .RequireRateLimiting("api");

app.MapGet("/v1/events", async (
        CertificateService service,
        CancellationToken cancellationToken) =>
        Results.Ok(await service.ListEventsAsync(cancellationToken)))
    .RequireRateLimiting("api");

app.MapGet("/v1/foundry/status", async (FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.StatusAsync(ct))).RequireRateLimiting("api");
app.MapPost("/v1/foundry/enroll", async (FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.IssueAsync(null, ct))).RequireRateLimiting("api");
app.MapPost("/v1/foundry/{id}/renew", async (string id, FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.IssueAsync(id, ct))).RequireRateLimiting("api");
app.MapPost("/v1/foundry/{id}/verify", async (string id, FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.VerifyAsync(id, ct))).RequireRateLimiting("api");
app.MapPost("/v1/foundry/{id}/register", async (string id, FoundryRegistrationRequest request, FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.RegisterAsync(id, request, ct))).RequireRateLimiting("api");
app.MapPost("/v1/foundry/{id}/graph-diagnostics", async (string id, FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.DiagnoseGraphAsync(id, ct))).RequireRateLimiting("api");
app.MapGet("/v1/foundry/{id}/public", async (string id, FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.PublicCredentialAsync(id, ct))).RequireRateLimiting("api");
app.MapPost("/v1/foundry/call", async (FoundryCallRequest request, FoundryRuntime runtime, CancellationToken ct) =>
    Results.Ok(await runtime.InvokeAsync(request, ct))).RequireRateLimiting("api");

if (tokenAuthConfigured)
{
    app.MapGet("/maintenance/actions", async (
            HttpContext context,
            string assetId,
            TimeProvider clock,
            CancellationToken cancellationToken) =>
        {
            if (!MaintenanceAuthorization.IsValidAssetId(assetId))
            {
                throw new ApiException(400, "invalid_asset_id", "Use an asset ID such as P-103.");
            }

            if (!MaintenanceAuthorization.HasRequiredIdentity(
                    context.User, "Maintenance.Execute", agentIdClaim, allowedAgentId!))
            {
                throw new ApiException(403, "not_authorized",
                    "The token must include the Maintenance.Execute role and the configured agent identity.");
            }

            return Results.Ok(MaintenanceAuthorization.CreateResponse(
                assetId, "entra-token", clock));
        })
        .RequireAuthorization()
        .RequireRateLimiting("api");
}
else
{
    app.MapGet("/maintenance/actions", () =>
            Results.Json(
                new ApiError("pattern_a_not_configured",
                    "Set the Entra tenant, API audience, and allowed agent ID to enable token authentication.",
                    Guid.NewGuid().ToString("N")),
                statusCode: StatusCodes.Status503ServiceUnavailable))
        .RequireRateLimiting("api");
}

app.MapGet("/maintenance/actions-mtls", async (
        HttpContext context,
        string assetId,
        CertificateService service,
        DemoRuntime runtime,
        FoundryRuntime foundry,
        CancellationToken cancellationToken) =>
    {
        if (!MaintenanceAuthorization.IsValidAssetId(assetId))
        {
            throw new ApiException(400, "invalid_asset_id", "Use an asset ID such as P-103.");
        }

        var clientCertificate = await context.Connection.GetClientCertificateAsync();
        if (clientCertificate is null)
        {
            throw new ApiException(401, "client_certificate_required", "Present an active client certificate.");
        }

        var thumbprint = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(clientCertificate.RawData));
        var record = await service.FindActiveByThumbprintAsync(thumbprint, cancellationToken);
        var demoAllowed = demoEnabled && record is not null && runtime.Owns(record.CertificateId);
        var foundryAllowed = record is not null && await foundry.AllowsMtlsAsync(record, cancellationToken);
        if (!mtlsAuthConfigured && !demoEnabled && !foundryOptions.Enabled)
        {
            throw new ApiException(503, "pattern_b_not_configured",
                "Set the allowed agent, blueprint, and certificate thumbprint to enable mTLS authorization.");
        }

        if (record is null ||
            (!demoAllowed && !foundryAllowed &&
            (!record.ThumbprintSha256.Equals(mtlsAllowedThumbprint, StringComparison.OrdinalIgnoreCase) ||
            record.Agent.AgentIdentityId != mtlsAllowedAgentId ||
            record.Agent.AgentIdentityBlueprintId != mtlsAllowedBlueprintId)))
        {
            throw new ApiException(403, "certificate_inactive",
                "The client certificate is unknown, inactive, or not linked to the allowed agent blueprint.");
        }

        return Results.Ok(MaintenanceAuthorization.CreateResponse(
            assetId, "direct-mtls", timeProvider));
    })
    .RequireRateLimiting("api");

app.Run();

static int GetPort(string name, int defaultPort)
{
    var value = Environment.GetEnvironmentVariable(name);
    if (value is null)
    {
        return defaultPort;
    }

    return int.TryParse(value, out var port) && port is > 0 and < 65536
        ? port
        : throw new InvalidOperationException($"{name} must be a valid TCP port.");
}

public sealed record CertificateDownloadRequest
{
    public string Format { get; init; } = "pem";
    public bool IncludeChain { get; init; } = true;
}

public partial class Program { }
