using System.Net;
using System.Threading.RateLimiting;
using AgentCertBoss.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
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
    ?? throw new InvalidOperationException("Set CERT_CA_PASSWORD before starting the certificate service.");
if (caPassword.StartsWith("@Microsoft.KeyVault(", StringComparison.Ordinal))
{
    throw new InvalidOperationException("The Key Vault password reference is unresolved. Fix managed identity access before starting the certificate authority.");
}
var authority = new CertificateAuthority(dataDirectory, caPassword, timeProvider);
var storePath = Path.Combine(dataDirectory, "inventory.json");
var listenAddress = IPAddress.Parse(
    Environment.GetEnvironmentVariable("CERT_LISTEN_ADDRESS") ?? IPAddress.Loopback.ToString());
var httpPort = GetPort("CERT_HTTP_PORT", 8080);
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
});

builder.Services.AddSingleton(timeProvider);
builder.Services.AddSingleton(authority);
builder.Services.AddSingleton<ICertificateStore>(_ => new JsonCertificateStore(storePath));
builder.Services.AddSingleton<CertificateService>();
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
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
builder.Services.AddAuthorization();
var authentication = builder.Services.AddAuthentication();
var tenantId = Environment.GetEnvironmentVariable("CERT_API_TENANT_ID");
var apiAudience = Environment.GetEnvironmentVariable("CERT_API_AUDIENCE");
var callerIds = Environment.GetEnvironmentVariable("CERT_API_CALLER_IDS");
var tokenAuthConfigured = new[] { tenantId, apiAudience, callerIds }.Any(value => !string.IsNullOrWhiteSpace(value));
var allowedCallers = new HashSet<Guid>();
if (tokenAuthConfigured)
{
    if (!Guid.TryParse(tenantId, out var tenant) || tenant == Guid.Empty ||
        string.IsNullOrWhiteSpace(apiAudience) || string.IsNullOrWhiteSpace(callerIds))
    {
        throw new InvalidOperationException("Set CERT_API_TENANT_ID, CERT_API_AUDIENCE, and CERT_API_CALLER_IDS together. The tenant and caller IDs must be GUIDs.");
    }
    foreach (var value in callerIds.Split(','))
    {
        if (!Guid.TryParse(value.Trim(), out var caller) || caller == Guid.Empty)
        {
            throw new InvalidOperationException("CERT_API_CALLER_IDS must contain comma-separated caller object ID GUIDs.");
        }
        allowedCallers.Add(caller);
    }

    authentication.AddJwtBearer(options =>
    {
        options.Authority = $"https://login.microsoftonline.com/{tenant:D}/v2.0";
        options.Audience = apiAudience;
        options.MapInboundClaims = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = options.Authority,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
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
           !string.Equals(origin.Scheme, context.Request.Scheme, StringComparison.OrdinalIgnoreCase) ||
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
        context.Response.StatusCode = exception.StatusCode;
        await context.Response.WriteAsJsonAsync(
            new ApiError(exception.Code, exception.Message, context.TraceIdentifier),
            context.RequestAborted);
    }
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

var machineAccess = new object();
app.Use(async (context, next) =>
{
    if (context.Request.Headers.ContainsKey("Authorization"))
    {
        var result = tokenAuthConfigured &&
            context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? await context.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme)
                : AuthenticateResult.NoResult();
        if (!result.Succeeded || result.Principal is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await context.Response.WriteAsJsonAsync(new ApiError("unauthenticated",
                "A valid certificate API access token is required.", context.TraceIdentifier));
            return;
        }
        var canManage = result.Principal.IsInRole("Certificates.Manage") &&
            IsMachinePath(context.Request.Path);
        var canRead = result.Principal.IsInRole("Certificates.Read") &&
            IsReadOnlyMachineRequest(context);
        if (!Guid.TryParse(result.Principal.FindFirst("oid")?.Value, out var caller) ||
            !allowedCallers.Contains(caller) ||
            !(canManage || canRead))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ApiError("not_authorized",
                "This token cannot access the requested certificate service resource.", context.TraceIdentifier));
            return;
        }

        // Only a fully checked workload token may pass the browser password gate.
        context.User = result.Principal;
        context.Items[machineAccess] = true;
    }
    await next();
});
sharedAccess?.Use(app, context => context.Items.ContainsKey(machineAccess));
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new
{
    status = "ok",
    certificateAuthority = "ready",
    inventory = "json",
    browserAccess = accessMode,
    machineAuthenticationConfigured = tokenAuthConfigured
})).RequireRateLimiting("api");
foreach (var page in new[] { "/", "/about", "/status", "/reference" })
{
    app.MapFallbackToFile(page, "index.html");
}
if (sharedAccess is null)
{
    app.MapGet("/logout", () => Results.Redirect("/"));
}

app.MapGet("/v1/issuer", (CertificateAuthority issuer) => Results.Ok(new
{
    certificatePem = issuer.GetCaCertificatePem(),
    policies = new[]
    {
        new
        {
            template = "ClientAuthentication",
            keyType = "RSA",
            keyLengths = new[] { 2048, 3072, 4096 },
            minimumValidityDays = 1,
            maximumValidityDays = 30,
            exportablePrivateKey = false,
            useCases = new[] { "service", "device", "automation" },
            metadata = new Dictionary<string, string[]>
            {
                ["environment"] = ["test", "local-demo", "azure-demo"],
                ["businessUnit"] = ["Demo"],
                ["workloadType"] = ["service", "device", "automation"]
            }
        }
    }
})).RequireRateLimiting("api");

app.MapPost("/v1/certificates/enroll/csr", async (
        CsrEnrollmentRequest request, CertificateService service, CancellationToken cancellationToken) =>
        Results.Ok(await service.EnrollAsync(request, cancellationToken)))
    .RequireRateLimiting("api");
app.MapGet("/v1/certificates", async (
        string? ownerReference, string? useCase, string? status,
        CertificateService service, CancellationToken cancellationToken) =>
    {
        if (status is not null &&
            status is not ("issued" or "renewed" or "revoked" or "retired" or "expired"))
        {
            throw new ApiException(400, "invalid_status", "Use a supported certificate status.");
        }
        if (useCase is not null && useCase is not ("service" or "device" or "automation"))
        {
            throw new ApiException(400, "invalid_use_case", "Use service, device, or automation.");
        }
        return Results.Ok(await service.ListAsync(ownerReference, useCase, status, cancellationToken));
    }).RequireRateLimiting("api");
app.MapGet("/v1/certificates/{certificateId}", async (
        string certificateId, CertificateService service, CancellationToken cancellationToken) =>
        Results.Ok(await service.GetAsync(certificateId, cancellationToken)))
    .RequireRateLimiting("api");
app.MapPost("/v1/certificates/{certificateId}/download", async (
        string certificateId, CertificateDownloadRequest? request,
        CertificateService service, CancellationToken cancellationToken) =>
        Results.Ok(await service.DownloadAsync(certificateId,
            request?.Format ?? "pem", request?.IncludeChain ?? true, cancellationToken)))
    .RequireRateLimiting("api");
app.MapPost("/v1/certificates/{certificateId}/renew", async (
        string certificateId, CsrRenewalRequest request,
        CertificateService service, CancellationToken cancellationToken) =>
        Results.Ok(await service.RenewAsync(certificateId, request, cancellationToken)))
    .RequireRateLimiting("api");
app.MapPost("/v1/certificates/{certificateId}/revoke", async (
        string certificateId, RevokeCertificateRequest request,
        CertificateService service, CancellationToken cancellationToken) =>
        Results.Ok(await service.RevokeAsync(certificateId, request, cancellationToken)))
    .RequireRateLimiting("api");
app.MapGet("/v1/events", async (CertificateService service, CancellationToken cancellationToken) =>
        Results.Ok(await service.ListEventsAsync(cancellationToken)))
    .RequireRateLimiting("api");
app.MapGet("/v1/certificates/events", async (CertificateService service, CancellationToken cancellationToken) =>
        Results.Ok(await service.ListEventsAsync(cancellationToken)))
    .RequireRateLimiting("api");

app.Run();

static bool IsMachinePath(PathString path) =>
    path.StartsWithSegments("/v1/certificates") || path == "/v1/issuer";

// Match only the three inventory routes, not other routes that share their URL prefix.
static bool IsReadOnlyMachineRequest(HttpContext context) =>
    HttpMethods.IsGet(context.Request.Method) &&
    context.GetEndpoint() is RouteEndpoint endpoint &&
    endpoint.RoutePattern.RawText is "/v1/issuer" or "/v1/certificates" or "/v1/certificates/{certificateId}";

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
