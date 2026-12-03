using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AgentCertBoss.Api;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.RegularExpressions;

namespace AgentCertBoss.Tests;

public sealed class ApiIntegrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"agentcertboss-api-{Guid.NewGuid():N}");
    private readonly string? _oldDataDirectory = Environment.GetEnvironmentVariable("CERT_DATA_DIR");
    private readonly string? _oldPassword = Environment.GetEnvironmentVariable("CERT_CA_PASSWORD");
    private readonly DemoApiFactory _factory;
    private readonly HttpClient _client;

    public ApiIntegrationTests()
    {
        Environment.SetEnvironmentVariable("CERT_DATA_DIR", _directory);
        Environment.SetEnvironmentVariable("CERT_CA_PASSWORD", "api-test-passphrase");
        Environment.SetEnvironmentVariable("ENTRA_TENANT_ID", null);
        Environment.SetEnvironmentVariable("ENTRA_API_AUDIENCE", null);
        Environment.SetEnvironmentVariable("ENTRA_ALLOWED_AGENT_ID", null);
        _factory = new DemoApiFactory();
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task HealthAndUnconfiguredTokenPathReturnDocumentedResponses()
    {
        var health = await _client.GetFromJsonAsync<Dictionary<string, string>>("/health");
        var patternA = await _client.GetAsync("/maintenance/actions?assetId=P-103");

        Assert.Equal("ok", health!["status"]);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, patternA.StatusCode);
        Assert.Equal("pattern_a_not_configured", (await patternA.Content.ReadFromJsonAsync<ApiError>())!.Code);
    }

    [Fact]
    public async Task CertificateLifecycleRoutesSupportEnrollListDownloadRenewAndRevoke()
    {
        var enrollment = await _client.PostAsJsonAsync("/v1/certificates/enroll/csr", CreateEnrollmentRequest());
        Assert.Equal(HttpStatusCode.OK, enrollment.StatusCode);
        var issued = (await enrollment.Content.ReadFromJsonAsync<CertificateRecord>())!;

        var list = await _client.GetFromJsonAsync<CertificateRecord[]>("/v1/certificates?agentIdentityId=sample-agent-id");
        Assert.Single(list!);

        var download = await _client.PostAsync(
            $"/v1/certificates/{issued.CertificateId}/download",
            JsonContent.Create(new CertificateDownloadRequest { Format = "pem", IncludeChain = false }));
        var downloaded = (await download.Content.ReadFromJsonAsync<CertificateDownloadResponse>())!;
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Contains("BEGIN CERTIFICATE", System.Text.Encoding.ASCII.GetString(
            Convert.FromBase64String(downloaded.ContentBase64)));

        var renewed = await _client.PostAsJsonAsync(
            $"/v1/certificates/{issued.CertificateId}/renew",
            new CsrRenewalRequest
            {
                CsrBase64 = CreateCsr(),
                Subject = "CN=agentcertboss-maintenance-agent",
                San = ["URI:agentid://agentcertboss-maintenance-agent"],
                Reason = "scheduled_rotation"
            });
        var replacement = (await renewed.Content.ReadFromJsonAsync<CertificateRecord>())!;
        Assert.Equal("renewed", replacement.Status);

        var revoke = await _client.PostAsJsonAsync(
            $"/v1/certificates/{replacement.CertificateId}/revoke",
            new RevokeCertificateRequest { Reason = "key_compromise" });
        Assert.Equal("revoked", (await revoke.Content.ReadFromJsonAsync<CertificateRecord>())!.Status);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.GetAsync("/v1/certificates/not-a-certificate")).StatusCode);
    }

    [Fact]
    public async Task InvalidStatusUsesSharedErrorResponse()
    {
        var response = await _client.GetAsync("/v1/certificates?status=unknown");
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_status", error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.CorrelationId));
    }

    [Fact]
    public async Task BrowserCrossOriginMutationsAreRejectedBeforeEnrollment()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/demo/enroll")
        {
            Content = JsonContent.Create(new { })
        };
        request.Headers.Add("Origin", "https://untrusted.invalid");
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("cross_origin_denied", (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task RuntimeIsDisabledByDefaultAndHealthDoesNotClaimEntraRegistration()
    {
        var response = await _client.PostAsJsonAsync("/v1/demo/enroll", new { });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("demo_disabled", (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
        var status = await _client.GetStringAsync("/v1/demo/status");
        Assert.Contains("\"entraRegistration\":\"not-verified\"", status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TokenEndpointChecksSignatureIssuerAudienceLifetimeRoleAndIdentity(bool sharedPasswordMode)
    {
        const string tenant = "00000000-0000-0000-0000-000000000001";
        const string issuer = $"https://login.microsoftonline.com/{tenant}/v2.0";
        using var signingKey = RSA.Create(2048);
        using var attackerKey = RSA.Create(2048);
        var trustedKey = new RsaSecurityKey(signingKey) { KeyId = "test-signing-key" };
        Environment.SetEnvironmentVariable("ENTRA_TENANT_ID", tenant);
        Environment.SetEnvironmentVariable("ENTRA_API_AUDIENCE", "api://test-maintenance");
        Environment.SetEnvironmentVariable("ENTRA_ALLOWED_AGENT_ID", "authorized-agent");
        if (sharedPasswordMode)
        {
            Environment.SetEnvironmentVariable("CERT_ACCESS_MODE", "shared-password");
            Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", "test-only-shared-password-32-characters");
        }
        try
        {
            using var factory = new TokenApiFactory(trustedKey, issuer);
            using var client = factory.CreateClient();
            var cases = new[]
            {
                ("allowed", issuer, "api://test-maintenance", "authorized-agent", true, false, false, HttpStatusCode.OK),
                ("wrong-role", issuer, "api://test-maintenance", "authorized-agent", false, false, false, HttpStatusCode.Forbidden),
                ("wrong-identity", issuer, "api://test-maintenance", "other-agent", true, false, false, HttpStatusCode.Forbidden),
                ("wrong-audience", issuer, "api://other", "authorized-agent", true, false, false, HttpStatusCode.Unauthorized),
                ("wrong-issuer", "https://issuer.invalid", "api://test-maintenance", "authorized-agent", true, false, false, HttpStatusCode.Unauthorized),
                ("expired", issuer, "api://test-maintenance", "authorized-agent", true, true, false, HttpStatusCode.Unauthorized),
                ("wrong-signature", issuer, "api://test-maintenance", "authorized-agent", true, false, true, HttpStatusCode.Unauthorized)
            };
            foreach (var (name, tokenIssuer, audience, identity, role, expired, wrongKey, expected) in cases)
            {
                var credentials = new SigningCredentials(wrongKey
                    ? new RsaSecurityKey(attackerKey) { KeyId = trustedKey.KeyId }
                    : trustedKey, SecurityAlgorithms.RsaSha256);
                var claims = new List<Claim> { new("oid", identity) };
                if (role) { claims.Add(new Claim("roles", "Maintenance.Execute")); }
                var token = new JwtSecurityToken(tokenIssuer, audience, claims,
                    DateTime.UtcNow.AddMinutes(-20),
                    DateTime.UtcNow.AddMinutes(expired ? -10 : 10), credentials);
                using var request = new HttpRequestMessage(HttpMethod.Get, "/maintenance/actions?assetId=P-103");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
                    "Bearer", new JwtSecurityTokenHandler().WriteToken(token));
                using var response = await client.SendAsync(request);
                Assert.True(expected == response.StatusCode, $"{name}: expected {expected}, got {response.StatusCode}");
                if (sharedPasswordMode && name == "allowed")
                {
                    client.DefaultRequestHeaders.Authorization = request.Headers.Authorization;
                    Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/certificates")).StatusCode);
                    Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/foundry/status")).StatusCode);
                    client.DefaultRequestHeaders.Authorization = null;
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("ENTRA_TENANT_ID", null);
            Environment.SetEnvironmentVariable("ENTRA_API_AUDIENCE", null);
            Environment.SetEnvironmentVariable("ENTRA_ALLOWED_AGENT_ID", null);
            if (sharedPasswordMode)
            {
                Environment.SetEnvironmentVariable("CERT_ACCESS_MODE", null);
                Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", null);
            }
        }
    }

    [Fact]
    public async Task MtlSEndpointRejectsRequestsWithoutAClientCertificate()
    {
        var response = await _client.GetAsync("/maintenance/actions-mtls?assetId=P-103");
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("client_certificate_required", error.Code);
    }

    [Fact]
    public async Task SharedPasswordProtectsRoutesAndSupportsLoginAndLogoutWithoutEntra()
    {
        Environment.SetEnvironmentVariable("CERT_ACCESS_MODE", "shared-password");
        Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", "test-only-shared-password-32-characters");
        try
        {
            using var factory = new DemoApiFactory();
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
            foreach (var path in new[] { "/", "/agent", "/reference/known-issues.txt" })
            {
                var response = await client.GetAsync(path);
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.Equal("/login", response.Headers.Location!.OriginalString);
            }
            foreach (var path in new[] { "/v1/certificates", "/v1/demo/status", "/health", "/maintenance/actions-mtls?assetId=P-103" })
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
            }
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/login",
                new FormUrlEncodedContent(new Dictionary<string, string> { ["password"] = "wrong" }))).StatusCode);

            var login = await client.GetAsync("/login");
            var loginHtml = await login.Content.ReadAsStringAsync();
            Assert.Contains("No Microsoft or Azure account is needed", loginHtml);
            var token = Regex.Match(loginHtml, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
            Assert.NotEmpty(token);
            var wrong = await client.PostAsync("/login", LoginForm(token, "wrong"));
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
            Assert.Contains("not correct", await wrong.Content.ReadAsStringAsync());
            var valid = await client.PostAsync("/login", LoginForm(token, "test-only-shared-password-32-characters"));
            Assert.Equal(HttpStatusCode.Redirect, valid.StatusCode);
            var cookie = valid.Headers.GetValues("Set-Cookie").Single(value => value.Contains("__Host-AgentCertBoss.Session="));
            Assert.Contains("secure", cookie);
            Assert.Contains("httponly", cookie);
            Assert.Contains("samesite=strict", cookie);
            var sessionCookie = cookie.Split(';')[0];
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/certificates")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
            using var crossSite = new HttpRequestMessage(HttpMethod.Post, "/v1/demo/enroll")
            {
                Content = JsonContent.Create(new { })
            };
            crossSite.Headers.Add("Origin", "https://attacker.invalid");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(crossSite)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/logout", LoginForm("", ""))).StatusCode);
            var logoutHtml = await client.GetStringAsync("/logout");
            var logoutToken = Regex.Match(logoutHtml, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
            Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/logout", LoginForm(logoutToken, ""))).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/certificates")).StatusCode);

            // A password rotation must reject a previously valid, unexpired cookie.
            Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", "rotated-test-password-32-characters");
            using var rotatedFactory = new DemoApiFactory();
            using var rotatedClient = rotatedFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });
            using var oldSession = new HttpRequestMessage(HttpMethod.Get, "/v1/certificates");
            oldSession.Headers.Add("Cookie", sessionCookie);
            Assert.Equal(HttpStatusCode.Unauthorized, (await rotatedClient.SendAsync(oldSession)).StatusCode);

            using var forgedHeaders = new HttpRequestMessage(HttpMethod.Get, "/v1/certificates");
            forgedHeaders.Headers.Add("X-MS-CLIENT-PRINCIPAL", "forged");
            forgedHeaders.Headers.Add("X-Forwarded-For", "127.0.0.1");
            Assert.Equal(HttpStatusCode.Unauthorized, (await rotatedClient.SendAsync(forgedHeaders)).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CERT_ACCESS_MODE", null);
            Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", null);
        }
    }

    [Fact]
    public void SharedPasswordRejectsMissingShortOrUnresolvedSecrets()
    {
        foreach (var password in new[] { "", "short", "@Microsoft.KeyVault(VaultName=test;SecretName=missing)" })
        {
            Assert.Throws<InvalidOperationException>(() => new SharedPasswordAccess(password));
        }
        var access = new SharedPasswordAccess("test-only-shared-password-32-characters");
        Assert.False(access.Verify("different-password"));
        Assert.True(access.Verify("test-only-shared-password-32-characters"));
    }

    [Fact]
    public async Task LoginAttemptsHaveAHostWideRateLimit()
    {
        Environment.SetEnvironmentVariable("CERT_ACCESS_MODE", "shared-password");
        Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", "test-only-shared-password-32-characters");
        try
        {
            using var factory = new DemoApiFactory();
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            for (var attempt = 0; attempt < 10; attempt++)
            {
                Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/login", LoginForm("", "wrong"))).StatusCode);
            }
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/login", LoginForm("", "wrong"))).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CERT_ACCESS_MODE", null);
            Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", null);
        }
    }

    private static FormUrlEncodedContent LoginForm(string token, string password) => new(
        new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["password"] = password });

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        Environment.SetEnvironmentVariable("CERT_DATA_DIR", _oldDataDirectory);
        Environment.SetEnvironmentVariable("CERT_CA_PASSWORD", _oldPassword);
        Environment.SetEnvironmentVariable("ENTRA_TENANT_ID", null);
        Environment.SetEnvironmentVariable("ENTRA_API_AUDIENCE", null);
        Environment.SetEnvironmentVariable("ENTRA_ALLOWED_AGENT_ID", null);
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static CsrEnrollmentRequest CreateEnrollmentRequest() => new()
    {
        CsrBase64 = CreateCsr(),
        Subject = "CN=agentcertboss-maintenance-agent",
        San = ["URI:agentid://agentcertboss-maintenance-agent"],
        Agent = new AgentMetadata
        {
            AgentName = "agentcertboss-maintenance-agent",
            AgentIdentityId = "sample-agent-id",
            AgentIdentityBlueprintId = "sample-blueprint-id",
            Sponsor = "demo-sponsor"
        },
        Policy = new CertificatePolicy()
    };

    private static string CreateCsr()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=agentcertboss-maintenance-agent",
            key,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddUri(new Uri("agentid://agentcertboss-maintenance-agent"));
        request.CertificateExtensions.Add(san.Build());
        return Convert.ToBase64String(request.CreateSigningRequest());
    }

    private sealed class DemoApiFactory : WebApplicationFactory<Program> { }

    private sealed class TokenApiFactory(SecurityKey trustedKey, string issuer) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = issuer };
                    configuration.SigningKeys.Add(trustedKey);
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                }));
        }
    }
}
