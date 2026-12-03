using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using AgentCertBoss.Api;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace AgentCertBoss.Tests;

public sealed class ApiIntegrationTests : IDisposable
{
    private const string Password = "test-only-shared-password-32-characters";
    private const string Tenant = "00000000-0000-0000-0000-000000000001";
    private const string Issuer = $"https://login.microsoftonline.com/{Tenant}/v2.0";
    private const string Audience = "00000000-0000-0000-0000-000000000004";
    private const string Caller = "00000000-0000-0000-0000-000000000002";
    private const string OtherCaller = "00000000-0000-0000-0000-000000000003";
    private readonly string _directory = Path.Combine(Directory.GetCurrentDirectory(), $".pki-api-test-{Guid.NewGuid():N}");
    private readonly Dictionary<string, string?> _oldEnvironment;
    private readonly CertificateApiFactory _factory;
    private readonly HttpClient _client;

    public ApiIntegrationTests()
    {
        _oldEnvironment = new[]
        {
            "CERT_DATA_DIR", "CERT_CA_PASSWORD", "CERT_ACCESS_MODE", "CERT_SHARED_PASSWORD",
            "CERT_API_TENANT_ID", "CERT_API_AUDIENCE", "CERT_API_CALLER_IDS",
            "CERT_LISTEN_ADDRESS", "CERT_HTTP_PORT"
        }.ToDictionary(name => name, Environment.GetEnvironmentVariable);
        foreach (var name in _oldEnvironment.Keys)
        {
            Environment.SetEnvironmentVariable(name, null);
        }
        Environment.SetEnvironmentVariable("CERT_DATA_DIR", _directory);
        Environment.SetEnvironmentVariable("CERT_CA_PASSWORD", "api-test-passphrase");
        _factory = new CertificateApiFactory();
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task HealthAndIssuerDescribeOnlyTheCertificateService()
    {
        var health = await _client.GetFromJsonAsync<JsonElement>("/health");
        Assert.Equal("ok", health.GetProperty("status").GetString());
        Assert.Equal("ready", health.GetProperty("certificateAuthority").GetString());
        Assert.False(health.GetProperty("machineAuthenticationConfigured").GetBoolean());
        var issuer = await _client.GetFromJsonAsync<JsonElement>("/v1/issuer");
        using var certificate = X509Certificate2.CreateFromPem(issuer.GetProperty("certificatePem").GetString()!);
        Assert.False(certificate.HasPrivateKey);
        var policy = Assert.Single(issuer.GetProperty("policies").EnumerateArray());
        Assert.Equal("ClientAuthentication", policy.GetProperty("template").GetString());
        Assert.Equal(new[] { "service", "device", "automation" },
            policy.GetProperty("useCases").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact]
    public async Task CertificateRoutesSupportEnrollFilterGetDownloadRenewRevokeAndEvents()
    {
        var enrollment = await _client.PostAsJsonAsync("/v1/certificates/enroll/csr", CreateEnrollmentRequest());
        Assert.Equal(HttpStatusCode.OK, enrollment.StatusCode);
        var issued = (await enrollment.Content.ReadFromJsonAsync<CertificateRecord>())!;
        var list = await _client.GetFromJsonAsync<CertificateRecord[]>(
            "/v1/certificates?ownerReference=sample-workload-id&useCase=service&status=issued");
        Assert.Equal(issued.CertificateId, Assert.Single(list!).CertificateId);
        Assert.Equal(issued.Owner, (await _client.GetFromJsonAsync<CertificateRecord>(
            $"/v1/certificates/{issued.CertificateId}"))!.Owner);
        var download = await _client.PostAsJsonAsync(
            $"/v1/certificates/{issued.CertificateId}/download",
            new CertificateDownloadRequest { Format = "pem", IncludeChain = false });
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        var downloaded = (await download.Content.ReadFromJsonAsync<CertificateDownloadResponse>())!;
        Assert.Contains("BEGIN CERTIFICATE", System.Text.Encoding.ASCII.GetString(
            Convert.FromBase64String(downloaded.ContentBase64)));
        var renewed = await _client.PostAsJsonAsync(
            $"/v1/certificates/{issued.CertificateId}/renew",
            new CsrRenewalRequest { CsrBase64 = CreateCsr(), Reason = "scheduled_rotation" });
        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
        var replacement = (await renewed.Content.ReadFromJsonAsync<CertificateRecord>())!;
        Assert.Equal("renewed", replacement.Status);
        var revoke = await _client.PostAsJsonAsync(
            $"/v1/certificates/{replacement.CertificateId}/revoke",
            new RevokeCertificateRequest { Reason = "key_compromise" });
        Assert.Equal("revoked", (await revoke.Content.ReadFromJsonAsync<CertificateRecord>())!.Status);
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.GetAsync("/v1/certificates/not-a-certificate")).StatusCode);
        var events = await _client.GetFromJsonAsync<CertificateEvent[]>("/v1/events");
        Assert.Equal("sample-workload-id", events![0].OwnerReference);
        Assert.Equal(events.Length,
            (await _client.GetFromJsonAsync<CertificateEvent[]>("/v1/certificates/events"))!.Length);
    }

    [Theory]
    [InlineData("status=unknown", "invalid_status")]
    [InlineData("useCase=unknown", "invalid_use_case")]
    public async Task InvalidFiltersUseSharedErrorResponses(string query, string code)
    {
        var response = await _client.GetAsync($"/v1/certificates?{query}");
        var error = (await response.Content.ReadFromJsonAsync<ApiError>())!;
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.CorrelationId));
    }

    [Fact]
    public async Task BrowserCrossOriginMutationsAreRejectedBeforeEnrollment()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/certificates/enroll/csr")
        {
            Content = JsonContent.Create(CreateEnrollmentRequest())
        };
        request.Headers.Add("Origin", "https://untrusted.invalid");
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("cross_origin_denied", (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Theory]
    [InlineData("/v1/demo/status")]
    [InlineData("/v1/foundry/status")]
    [InlineData("/v1/monitor/status")]
    [InlineData("/maintenance/actions")]
    [InlineData("/maintenance/actions-mtls")]
    [InlineData("/agent")]
    [InlineData("/foundry")]
    [InlineData("/monitor")]
    public async Task RemovedWorkloadRoutesHaveNoEndpoints(string path)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MachineTokensRequireTrustedSignatureIssuerAudienceLifetimeRoleAndCaller(bool sharedPasswordMode)
    {
        using var signingKey = RSA.Create(2048);
        using var attackerKey = RSA.Create(2048);
        var trustedKey = new RsaSecurityKey(signingKey) { KeyId = "test-signing-key" };
        ConfigureMachineAccess();
        if (sharedPasswordMode)
        {
            ConfigureSharedAccess();
        }
        using var factory = new TokenApiFactory(trustedKey);
        using var client = factory.CreateClient();
        var cases = new[]
        {
            ("allowed", Issuer, Audience, Caller, "Certificates.Manage", false, false, HttpStatusCode.OK),
            ("read-allowed", Issuer, Audience, Caller, "Certificates.Read", false, false, HttpStatusCode.OK),
            ("wrong-role", Issuer, Audience, Caller, "Certificates.Other", false, false, HttpStatusCode.Forbidden),
            ("missing-role", Issuer, Audience, Caller, "", false, false, HttpStatusCode.Forbidden),
            ("wrong-identity", Issuer, Audience, OtherCaller, "Certificates.Manage", false, false, HttpStatusCode.Forbidden),
            ("missing-identity", Issuer, Audience, "", "Certificates.Manage", false, false, HttpStatusCode.Forbidden),
            ("wrong-audience", Issuer, "api://other", Caller, "Certificates.Manage", false, false, HttpStatusCode.Unauthorized),
            ("resource-uri-is-not-v2-audience", Issuer, $"api://{Audience}", Caller, "Certificates.Manage", false, false, HttpStatusCode.Unauthorized),
            ("wrong-issuer", "https://issuer.invalid", Audience, Caller, "Certificates.Manage", false, false, HttpStatusCode.Unauthorized),
            ("expired", Issuer, Audience, Caller, "Certificates.Manage", true, false, HttpStatusCode.Unauthorized),
            ("wrong-signature", Issuer, Audience, Caller, "Certificates.Manage", false, true, HttpStatusCode.Unauthorized)
        };
        foreach (var (name, issuer, audience, identity, role, expired, wrongKey, expected) in cases)
        {
            var key = wrongKey ? new RsaSecurityKey(attackerKey) { KeyId = trustedKey.KeyId } : trustedKey;
            using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/certificates");
            request.Headers.Authorization = Bearer(key, issuer, audience, identity, role, expired);
            using var response = await client.SendAsync(request);
            Assert.True(expected == response.StatusCode, $"{name}: expected {expected}, got {response.StatusCode}");
        }
        client.DefaultRequestHeaders.Authorization = Bearer(trustedKey);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/issuer")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/certificates/events")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(
            "/v1/certificates/enroll/csr", CreateEnrollmentRequest())).StatusCode);
        foreach (var path in new[]
        {
            "/", "/about", "/status", "/reference", "/reference/known-issues.txt",
            "/health", "/login", "/logout", "/v1/events", "/v1/admin", "/v1/certificates-other", "/v1/issuer/other"
        })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadRoleCanReadIssuerAndInventoryButCannotMutateOrOpenBrowserResources(bool sharedPasswordMode)
    {
        using var signingKey = RSA.Create(2048);
        var trustedKey = new RsaSecurityKey(signingKey);
        ConfigureMachineAccess();
        if (sharedPasswordMode)
        {
            ConfigureSharedAccess();
        }
        using var factory = new TokenApiFactory(trustedKey);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Bearer(trustedKey);
        var enrollment = await client.PostAsJsonAsync("/v1/certificates/enroll/csr", CreateEnrollmentRequest());
        Assert.Equal(HttpStatusCode.OK, enrollment.StatusCode);
        var issued = (await enrollment.Content.ReadFromJsonAsync<CertificateRecord>())!;

        client.DefaultRequestHeaders.Authorization = Bearer(trustedKey, role: "Certificates.Read");
        foreach (var path in new[]
        {
            "/v1/issuer", "/v1/certificates?ownerReference=sample-workload-id",
            $"/v1/certificates/{issued.CertificateId}"
        })
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
        }
        foreach (var path in new[]
        {
            "/v1/certificates/enroll/csr", $"/v1/certificates/{issued.CertificateId}/renew",
            $"/v1/certificates/{issued.CertificateId}/revoke", $"/v1/certificates/{issued.CertificateId}/download"
        })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(path, new { })).StatusCode);
        }
        foreach (var path in new[]
        {
            "/", "/about", "/status", "/reference", "/reference/known-issues.txt",
            "/health", "/login", "/logout", "/v1/events", "/v1/certificates/events",
            "/v1/certificates-other", "/v1/issuer/other"
        })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(path)).StatusCode);
        }
        using var head = new HttpRequestMessage(HttpMethod.Head, "/v1/certificates");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(head)).StatusCode);
        Assert.Equal("issued", (await client.GetFromJsonAsync<CertificateRecord>(
            $"/v1/certificates/{issued.CertificateId}"))!.Status);
        Assert.Single((await client.GetFromJsonAsync<CertificateRecord[]>("/v1/certificates"))!);
        client.DefaultRequestHeaders.Authorization = Bearer(trustedKey, identity: OtherCaller, role: "Certificates.Read");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/v1/issuer")).StatusCode);
    }

    [Fact]
    public async Task MultipleConfiguredCallerObjectIdsAreAccepted()
    {
        using var signingKey = RSA.Create(2048);
        var trustedKey = new RsaSecurityKey(signingKey);
        ConfigureMachineAccess();
        Environment.SetEnvironmentVariable("CERT_API_CALLER_IDS", $"{Caller}, {OtherCaller}");
        using var factory = new TokenApiFactory(trustedKey);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = Bearer(trustedKey, identity: OtherCaller);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/certificates")).StatusCode);
    }

    [Fact]
    public async Task InvalidBearerTokensCannotFallBackToAValidBrowserCookie()
    {
        using var signingKey = RSA.Create(2048);
        var trustedKey = new RsaSecurityKey(signingKey);
        ConfigureMachineAccess();
        ConfigureSharedAccess();
        using var factory = new TokenApiFactory(trustedKey);
        using var client = BrowserClient(factory);
        await SignInAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/certificates")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/certificates")).StatusCode);
        client.DefaultRequestHeaders.Authorization = Bearer(trustedKey, identity: OtherCaller);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/v1/certificates")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task AnUnconfiguredMachineTokenCannotBypassThePasswordGate()
    {
        ConfigureSharedAccess();
        using var factory = new CertificateApiFactory();
        using var client = BrowserClient(factory);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/certificates")).StatusCode);
    }

    [Fact]
    public async Task SharedPasswordProtectsBrowserHealthAndInventoryAndSupportsCsrfProtectedLogoutAndRotation()
    {
        ConfigureSharedAccess();
        using var factory = new CertificateApiFactory();
        using var client = BrowserClient(factory);
        foreach (var path in new[] { "/", "/about", "/reference/known-issues.txt" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/login", response.Headers.Location!.OriginalString);
        }
        foreach (var path in new[] { "/v1/certificates", "/v1/issuer", "/v1/events", "/health" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/login", LoginForm("", "wrong"))).StatusCode);
        var loginHtml = await client.GetStringAsync("/login");
        Assert.Contains("No Microsoft or Azure account is needed", loginHtml);
        var token = FormToken(loginHtml);
        var wrong = await client.PostAsync("/login", LoginForm(token, "wrong"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Contains("not correct", await wrong.Content.ReadAsStringAsync());
        var valid = await client.PostAsync("/login", LoginForm(token, Password));
        Assert.Equal(HttpStatusCode.Redirect, valid.StatusCode);
        var cookie = valid.Headers.GetValues("Set-Cookie").Single(value => value.Contains("__Host-AgentCertBoss.Session="));
        Assert.Contains("secure", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        var sessionCookie = cookie.Split(';')[0];
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/v1/certificates")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        using var crossSite = new HttpRequestMessage(HttpMethod.Post, "/v1/certificates/enroll/csr")
        {
            Content = JsonContent.Create(CreateEnrollmentRequest())
        };
        crossSite.Headers.Add("Origin", "https://attacker.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(crossSite)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/logout", LoginForm("", ""))).StatusCode);
        var logoutToken = FormToken(await client.GetStringAsync("/logout"));
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/logout", LoginForm(logoutToken, ""))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/v1/certificates")).StatusCode);

        // A password change must reject old cookies even before they expire.
        Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", "rotated-test-password-32-characters");
        using var rotatedFactory = new CertificateApiFactory();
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

    [Fact]
    public void SharedPasswordRejectsMissingShortOrUnresolvedSecrets()
    {
        foreach (var password in new[] { "", "short", "@Microsoft.KeyVault(VaultName=test;SecretName=missing)" })
        {
            Assert.Throws<InvalidOperationException>(() => new SharedPasswordAccess(password));
        }
        var access = new SharedPasswordAccess(Password);
        Assert.False(access.Verify("different-password"));
        Assert.True(access.Verify(Password));
    }

    [Fact]
    public async Task LoginAttemptsHaveAHostWideRateLimit()
    {
        ConfigureSharedAccess();
        using var factory = new CertificateApiFactory();
        using var client = BrowserClient(factory);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/login", LoginForm("", "wrong"))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/login", LoginForm("", "wrong"))).StatusCode);
    }

    private static void ConfigureSharedAccess()
    {
        Environment.SetEnvironmentVariable("CERT_ACCESS_MODE", "shared-password");
        Environment.SetEnvironmentVariable("CERT_SHARED_PASSWORD", Password);
    }

    private static void ConfigureMachineAccess()
    {
        Environment.SetEnvironmentVariable("CERT_API_TENANT_ID", Tenant);
        Environment.SetEnvironmentVariable("CERT_API_AUDIENCE", Audience);
        Environment.SetEnvironmentVariable("CERT_API_CALLER_IDS", Caller);
    }

    private static HttpClient BrowserClient(WebApplicationFactory<Program> factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task SignInAsync(HttpClient client)
    {
        var token = FormToken(await client.GetStringAsync("/login"));
        Assert.Equal(HttpStatusCode.Redirect, (await client.PostAsync("/login", LoginForm(token, Password))).StatusCode);
    }

    private static string FormToken(string html)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);
        return token;
    }

    private static FormUrlEncodedContent LoginForm(string token, string password) => new(
        new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["password"] = password });

    private static AuthenticationHeaderValue Bearer(
        SecurityKey key, string issuer = Issuer, string audience = Audience,
        string identity = Caller, string role = "Certificates.Manage", bool expired = false)
    {
        var claims = new List<Claim>();
        if (identity.Length > 0) { claims.Add(new Claim("oid", identity)); }
        if (role.Length > 0) { claims.Add(new Claim("roles", role)); }
        var token = new JwtSecurityToken(issuer, audience, claims,
            DateTime.UtcNow.AddMinutes(-20), DateTime.UtcNow.AddMinutes(expired ? -10 : 10),
            new SigningCredentials(key, SecurityAlgorithms.RsaSha256));
        return new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        foreach (var (name, value) in _oldEnvironment)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static CsrEnrollmentRequest CreateEnrollmentRequest() => new()
    {
        CsrBase64 = CreateCsr(),
        Subject = "CN=sample-workload",
        San = ["URI:urn:workload:sample"],
        Owner = new CertificateOwner { Name = "sample-workload", UseCase = "service", Reference = "sample-workload-id" }
    };

    private static string CreateCsr()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=sample-workload", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddUri(new Uri("urn:workload:sample"));
        request.CertificateExtensions.Add(san.Build());
        return Convert.ToBase64String(request.CreateSigningRequest());
    }

    private sealed class CertificateApiFactory : WebApplicationFactory<Program> { }

    private sealed class TokenApiFactory(SecurityKey trustedKey) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    configuration.SigningKeys.Add(trustedKey);
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                }));
        }
    }
}
