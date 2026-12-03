using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.Core;
using CertificateAgent;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CertificateAgent.Tests;

public sealed class PortalAndHostTests
{
    [Fact]
    public async Task PortalRequiresItsOwnCookieRejectsCrossOriginAndProxiesCommandsOnlyToFoundry()
    {
        using var environment = new TestEnvironment("portal");
        using var factory = new Factory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/agent/status")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/login", new { password = "not-a-form" })).StatusCode);
        var html = await client.GetStringAsync("/login");
        Assert.Contains("Certificate Agent Lab", html);
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using var invalid = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token), ["password"] = "wrong" }));
        Assert.Equal(HttpStatusCode.Unauthorized, invalid.StatusCode);
        html = await client.GetStringAsync("/login");
        token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using var login = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token), ["password"] = TestEnvironment.Password }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), value => value.StartsWith("__Host-CertificateAgent.Session=", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/agent/status")).StatusCode);
        foreach (var action in new[] { "register", "verify", "renew", "retire" })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/v1/agent/cert_test/{action}", new { })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/v1/agent/enroll", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/v1/agent/run", new { certificateId = "cert_test", assetId = "P-103", flow = "both" })).StatusCode);
        Assert.Equal(7, factory.Cloud.HostedCalls);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/monitor/status")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/v1/monitor/logs")).StatusCode);
        using var crossOrigin = new HttpRequestMessage(HttpMethod.Post, "/v1/agent/enroll") { Content = JsonContent.Create(new { }) };
        crossOrigin.Headers.Add("Origin", "https://evil.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(crossOrigin)).StatusCode);
        factory.Cloud.FailHosted = true;
        var failure = await client.GetAsync("/v1/agent/status");
        Assert.Equal(HttpStatusCode.BadGateway, failure.StatusCode);
        Assert.Contains("No local", await failure.Content.ReadAsStringAsync());
        var logout = await client.GetStringAsync("/logout");
        token = Regex.Match(logout, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/logout", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["__RequestVerificationToken"] = WebUtility.HtmlDecode(token) }))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/agent/status")).StatusCode);
    }

    [Fact]
    public async Task FoundryInvocationsRunsLifecycleInsideTheSdkWithoutAVisitorPassword()
    {
        using var environment = new TestEnvironment("foundry");
        using var factory = new Factory();
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/readiness")).StatusCode);
        var status = await client.PostAsJsonAsync("/invocations", new { operation = "status" });
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Contains("foundry-hosted-agent-framework", await status.Content.ReadAsStringAsync());
        Assert.Equal(0, factory.Cloud.HostedCalls);
        var invalid = await client.PostAsJsonAsync("/invocations", new { operation = "not-supported" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/agent/status")).StatusCode);
    }

    [Fact]
    public async Task TargetRequiresChildRoleForTokenFlowAndDifferentRuntimeRoleForBindings()
    {
        using var environment = new TestEnvironment("target");
        using var key = RSA.Create(2048);
        using var factory = new Factory(new RsaSecurityKey(key) { KeyId = "trusted-signing-key" });
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/maintenance/actions?assetId=P-103")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/maintenance/actions-mtls?assetId=P-103")).StatusCode);
        foreach (var (identity, role, expected) in new[]
        {
            (TestEnvironment.Child, "Maintenance.Execute", HttpStatusCode.OK),
            (TestEnvironment.Child, "Other", HttpStatusCode.Forbidden),
            (TestEnvironment.Host, "Maintenance.Execute", HttpStatusCode.Forbidden)
        })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, identity, role));
            Assert.Equal(expected, (await client.GetAsync("/maintenance/actions?assetId=P-103")).StatusCode);
        }
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, TestEnvironment.Child, "Maintenance.Execute"));
        var binding = new PublicBinding("cert_test", new string('A', 64), TestEnvironment.Child, true);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/internal/bindings", binding)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(key, TestEnvironment.Host, "AgentRuntime.Manage"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/internal/bindings", binding)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/maintenance/actions?assetId=invalid")).StatusCode);
    }

    private static string Token(RSA key, string identity, string role) => new JwtSecurityTokenHandler().WriteToken(
        new JwtSecurityToken("https://issuer.test", TestEnvironment.Audience,
            [new Claim("oid", identity), new Claim("roles", role)], DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            new SigningCredentials(new RsaSecurityKey(key) { KeyId = "trusted-signing-key" }, SecurityAlgorithms.RsaSha256)));

    private sealed class Factory(SecurityKey? key = null) : WebApplicationFactory<Program>
    {
        public CloudHandler Cloud { get; } = new();
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TokenCredential>(new FixedCredential());
                services.AddSingleton(new HttpClient(Cloud));
                if (key is not null)
                {
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, jwt =>
                    {
                        var config = new OpenIdConnectConfiguration { Issuer = "https://issuer.test" };
                        config.SigningKeys.Add(key);
                        jwt.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(config);
                        jwt.TokenValidationParameters.ValidIssuer = "https://issuer.test";
                    });
                }
            });
        }
    }
    private sealed class FixedCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("test-host-token", DateTimeOffset.UtcNow.AddMinutes(10));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
    private sealed class CloudHandler : HttpMessageHandler
    {
        public int HostedCalls { get; private set; }
        public bool FailHosted { get; set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host == "vault.test") { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)); }
            Assert.Equal("foundry.test", request.RequestUri.Host);
            Assert.Contains("/endpoint/protocols/invocations", request.RequestUri.AbsolutePath);
            if (HostedCalls == 0) { Assert.DoesNotContain("agent_session_id", request.RequestUri.Query); }
            else { Assert.Contains("agent_session_id=portal-owned-test-session-1234", request.RequestUri.Query); }
            HostedCalls++;
            var response = new HttpResponseMessage(FailHosted ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            { Content = JsonContent.Create(new { receivedBy = "foundry-endpoint" }) };
            response.Headers.Add("x-agent-session-id", "portal-owned-test-session-1234");
            return Task.FromResult(response);
        }
    }
    private sealed class TestEnvironment : IDisposable
    {
        public const string Password = "test-only-shared-password-32-characters";
        public const string Child = "9155d9f7-1d04-456b-a92d-9be9e7664872";
        public const string Host = "09cdea74-ba6d-418f-8fc4-2034c07231f4";
        public const string Audience = "4fa5a946-e230-467d-8715-250a2e351c5d";
        private readonly Dictionary<string, string?> _old = [];
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "certagent-" + Guid.NewGuid().ToString("N"));
        public TestEnvironment(string mode)
        {
            foreach (var pair in new Dictionary<string, string>
            {
                ["CERTAGENT_MODE"] = mode,
                ["CERTAGENT_TENANT_ID"] = Guid.NewGuid().ToString(),
                ["CERTAGENT_ID"] = Child,
                ["CERTAGENT_BLUEPRINT_ID"] = Guid.NewGuid().ToString(),
                ["CERTAGENT_BLUEPRINT_OBJECT_ID"] = Guid.NewGuid().ToString(),
                ["CERTAGENT_API_AUDIENCE"] = Audience,
                ["CERTAGENT_PKI_AUDIENCE"] = Guid.NewGuid().ToString(),
                ["CERTAGENT_PKI_URL"] = "https://pki.test",
                ["CERTAGENT_MAINTENANCE_URL"] = "https://target.test",
                ["AZURE_AI_PROJECT_ENDPOINT"] = "https://foundry.test/api/projects/demo",
                ["CERTAGENT_VAULT_URL"] = "https://vault.test",
                ["CERTAGENT_WORKSPACE_RESOURCE_ID"] = "/subscriptions/fd38bfe4-1b60-405d-bff9-020f3ff54d88/resourceGroups/demo/providers/Microsoft.OperationalInsights/workspaces/log-demo",
                ["CERT_MONITOR_ENABLED"] = "0",
                ["CERTAGENT_SESSION_ID"] = Guid.NewGuid().ToString(),
                ["CERTAGENT_HOST_PRINCIPAL_ID"] = Host,
                ["CERTAGENT_DATA_DIR"] = _directory,
                ["WEBSITE_SITE_NAME"] = "test-site",
                ["CERT_SHARED_PASSWORD"] = Password
            })
            {
                _old[pair.Key] = Environment.GetEnvironmentVariable(pair.Key);
                Environment.SetEnvironmentVariable(pair.Key, pair.Value);
            }
        }
        public void Dispose()
        {
            foreach (var pair in _old) { Environment.SetEnvironmentVariable(pair.Key, pair.Value); }
            if (Directory.Exists(_directory)) { Directory.Delete(_directory, recursive: true); }
        }
    }
}
