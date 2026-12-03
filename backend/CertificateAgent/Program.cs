using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Azure.AI.AgentServer.Invocations;
using Azure.AI.Projects;
using Azure.Core;
using Azure.Identity;
using CertificateAgent;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var mode = Environment.GetEnvironmentVariable("CERTAGENT_MODE") ?? "foundry";
if (mode is not ("foundry" or "portal" or "target")) { throw new InvalidOperationException("Use foundry, portal or target host mode."); }
var hosted = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")) ||
    !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FOUNDRY_AGENT_ID"));
builder.WebHost.UseUrls($"http://{(hosted ? "0.0.0.0" : "127.0.0.1")}:{Environment.GetEnvironmentVariable("PORT") ?? "8088"}");
builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = 64 * 1024);
var options = AgentOptions.FromEnvironment();
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
builder.Services.AddSingleton(services => new AIProjectClient(
    new Uri(options.ProjectEndpoint), services.GetRequiredService<TokenCredential>()));
builder.Services.AddSingleton(_ => new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(4) });
builder.Services.AddSingleton<PkiClient>();
builder.Services.AddSingleton<CredentialVault>();
builder.Services.AddSingleton<AgentCertificateClient>();
builder.Services.AddSingleton<AgentWorkload>();
if (Environment.GetEnvironmentVariable("FAKE_AI") == "1") { builder.Services.AddSingleton<IAgentReasoner, PracticeReasoner>(); }
else { builder.Services.AddSingleton<IAgentReasoner, FrameworkReasoner>(); }
builder.Services.AddSingleton<ICertificateTransport, CertificateTransport>();
builder.Services.AddSingleton<HostedAgentClient>();
builder.Services.AddSingleton(_ => RequestTelemetry.FromEnvironment(
    builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot")));
builder.Services.AddSingleton(services => new MonitorReader(
    services.GetRequiredService<RequestTelemetry>(), services.GetRequiredService<HttpClient>(), options.WorkspaceId));
builder.Services.AddRateLimiter(rate =>
{
    rate.RejectionStatusCode = 429;
    rate.AddFixedWindowLimiter("login", limit => { limit.PermitLimit = 10; limit.Window = TimeSpan.FromMinutes(1); limit.QueueLimit = 0; });
    rate.AddFixedWindowLimiter("api", limit => { limit.PermitLimit = 60; limit.Window = TimeSpan.FromMinutes(1); limit.QueueLimit = 0; });
});
builder.Services.AddAuthorization();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(jwt =>
{
    jwt.Authority = $"https://login.microsoftonline.com/{options.TenantId}/v2.0";
    jwt.Audience = options.ApiAudience;
    jwt.MapInboundClaims = false;
    jwt.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        RoleClaimType = "roles",
        ClockSkew = TimeSpan.FromMinutes(1)
    };
});
if (mode == "foundry")
{
    builder.Services.AddInvocationsServer();
    builder.Services.AddScoped<Azure.AI.AgentServer.Invocations.InvocationHandler, CertificateInvocationHandler>();
}
builder.Services.AddCertificateForwarding(forwarding =>
{
    forwarding.CertificateHeader = "X-ARR-ClientCert";
    forwarding.HeaderConverter = header => X509CertificateLoader.LoadCertificate(Convert.FromBase64String(header));
});
PortalAccess? access = mode == "portal" ? new PortalAccess(
    Environment.GetEnvironmentVariable("CERT_SHARED_PASSWORD") ?? "") : null;
access?.Configure(builder);
var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
    try { await next(); }
    catch (ApiException error)
    {
        app.Logger.LogWarning("Certificate-agent operation rejected: {Code}.", error.Code);
        context.Response.StatusCode = error.StatusCode;
        await context.Response.WriteAsJsonAsync(new ApiError(error.Code, error.Message, context.TraceIdentifier));
    }
    catch (HttpRequestException)
    {
        app.Logger.LogWarning("A fixed upstream service could not be reached.");
        context.Response.StatusCode = 502;
        await context.Response.WriteAsJsonAsync(new ApiError("upstream_unavailable", "A required service could not be reached. No successful result is assumed.", context.TraceIdentifier));
    }
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
if (mode == "foundry")
{
    _ = app.Services.GetRequiredService<RequestTelemetry>();
    // Foundry invokes this endpoint in the .NET hosted sandbox. Status and
    // lifecycle commands use no model. Only "run" calls the Agent Framework.
    app.MapGet("/readiness", () => Results.Ok(new { ready = true }));
    app.MapInvocationsServer();
}
else if (mode == "portal")
{
    access!.Use(app);
    app.UseDefaultFiles();
    app.UseStaticFiles();
    app.MapGet("/health", () => Results.Ok(new { status = "configured", mode, modelCalled = false }));
    app.MapGet("/v1/agent/status", async (HostedAgentClient hosted, CancellationToken ct) =>
        Results.Ok(await hosted.SendAsync(new AgentCommand("status"), ct))).RequireRateLimiting("api");
    app.MapPost("/v1/agent/enroll", async (HostedAgentClient hosted, CancellationToken ct) =>
        Results.Ok(await hosted.SendAsync(new AgentCommand("enroll"), ct))).RequireRateLimiting("api");
    foreach (var action in new[] { "register", "verify", "renew", "retire" })
    {
        var operation = action;
        app.MapPost($"/v1/agent/{{id}}/{operation}", async (string id, HostedAgentClient hosted, CancellationToken ct) =>
            Results.Ok(await hosted.SendAsync(new AgentCommand(operation, id), ct))).RequireRateLimiting("api");
    }
    app.MapPost("/v1/agent/run", async (RunRequest request, HostedAgentClient hosted, CancellationToken ct) =>
        Results.Ok(await hosted.SendAsync(new AgentCommand("run", request.CertificateId, request.AssetId, request.Flow), ct))).RequireRateLimiting("api");
    app.MapGet("/v1/monitor/status", (MonitorReader reader) => Results.Ok(reader.Status()));
    app.MapGet("/v1/monitor/logs", async (MonitorReader reader, CancellationToken ct) => Results.Ok(await reader.ReadAsync(ct))).RequireRateLimiting("api");
    foreach (var page in new[] { "/foundry", "/monitor", "/about", "/status", "/reference" }) { app.MapFallbackToFile(page, "index.html"); }
}
else
{
    // Only the Azure front end may forward the TLS certificate. Never enable
    // this header on a directly internet-facing Kestrel listener.
    if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME")))
    {
        throw new InvalidOperationException("The remote TLS target requires the App Service certificate-forwarding boundary.");
    }
    app.UseCertificateForwarding();
    MaintenanceApi.Map(app, options);
    app.MapGet("/health", () => Results.Ok(new { status = "ready", mode, modelCalled = false }));
}
app.Run();

public sealed record RunRequest(string CertificateId, string AssetId, string Flow = "both");
public partial class Program;
