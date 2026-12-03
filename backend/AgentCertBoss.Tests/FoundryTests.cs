using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AgentCertBoss.Api;
using Azure.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;

namespace AgentCertBoss.Tests;

public sealed class FoundryTests
{
    private static FoundryOptions Options(string directory) => new(true,
        "https://test.services.ai.azure.com/api/projects/demo", "test-agent", "1",
        Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
        Guid.NewGuid().ToString(), directory, "test-only-encrypted-pfx-password", 0, 0);

    [Fact]
    public async Task CertificateClientSignsAssertionsAndUsesBothRealIdentityHops()
    {
        var options = Options("");
        using var rsa = RSA.Create(2048);
        var csr = new CertificateRequest("CN=test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var handler = new CloudHandler { BlueprintId = options.BlueprintId, ReadbackLag = 1, ETag = "\"snapshot-1\"" };
        handler.Keys.Add(JsonSerializer.SerializeToElement(AgentCertificateClient.PublicKey(cert, Guid.NewGuid())));
        var preservedKey = handler.Keys[0].GetRawText();
        using var http = new HttpClient(handler);
        var client = new AgentCertificateClient(http, options, new FixedCredential());
        Assert.Equal("agent-token", await client.AgentTokenAsync(cert, default));
        Assert.Equal(2, handler.Forms.Count);
        Assert.Equal(options.BlueprintId, handler.Forms[0]["client_id"]);
        Assert.Equal(options.AgentIdentityId, handler.Forms[0]["fmi_path"]);
        Assert.Equal("api://AzureADTokenExchange/.default", handler.Forms[0]["scope"]);
        Assert.Equal(options.AgentIdentityId, handler.Forms[1]["client_id"]);
        Assert.Equal($"api://{options.ApiAudience}/.default", handler.Forms[1]["scope"]);
        Assert.Equal("exchange-token", handler.Forms[1]["client_assertion"]);
        var assertion = handler.Forms[0]["client_assertion"];
        var validator = new JwtSecurityTokenHandler();
        validator.ValidateToken(assertion, new TokenValidationParameters
        {
            ValidIssuer = options.BlueprintId,
            ValidAudience = $"https://login.microsoftonline.com/{options.TenantId}/oauth2/v2.0/token",
            IssuerSigningKey = new X509SecurityKey(cert),
            ValidateLifetime = true
        }, out _);
        var jwt = validator.ReadJwtToken(assertion);
        Assert.Equal(Base64UrlEncoder.Encode(cert.GetCertHash()), jwt.Header.X5t);
        Assert.Equal(options.BlueprintId, jwt.Subject);
        Assert.True(jwt.ValidTo - jwt.ValidFrom < TimeSpan.FromMinutes(6));
        using var replacementRsa = RSA.Create(2048);
        var replacementCsr = new CertificateRequest("CN=replacement", replacementRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var replacement = replacementCsr.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var id = Guid.NewGuid();
        var added = await client.AddKeyAsync(cert, replacement, id, default);
        Assert.Equal(id, added.GetProperty("keyId").GetGuid());
        var repeated = await client.AddKeyAsync(cert, replacement, Guid.NewGuid(), default);
        Assert.Equal(id, repeated.GetProperty("keyId").GetGuid());
        Assert.Equal(2, handler.Keys.Count);
        Assert.Equal(preservedKey, handler.Keys[0].GetRawText());
        await client.RemoveKeyAsync(cert, id, default);
        Assert.Equal(2, handler.PatchRequests);
        Assert.Single(handler.Keys);
        await client.RemoveKeyAsync(cert, id, default);
        Assert.Equal(10, handler.Forms.Count);
        var diagnostic = JsonSerializer.SerializeToElement(await client.DiagnoseGraphAsync(cert, default));
        Assert.Equal(2, diagnostic.GetProperty("results").GetArrayLength());
        Assert.All(diagnostic.GetProperty("results").EnumerateArray(), result =>
            Assert.Equal(200, result.GetProperty("readOnlyGraphStatus").GetInt32()));
        handler.TokenDenied = true;
        var denied = await Assert.ThrowsAsync<ApiException>(() => client.AgentTokenAsync(cert, default));
        Assert.Equal("entra_token_denied", denied.Code);
        Assert.DoesNotContain(assertion, denied.Message);
        handler.TokenDenied = false;
        handler.GraphDenied = true;
        var graph = await Assert.ThrowsAsync<ApiException>(() => client.RemoveKeyAsync(cert, id, default));
        Assert.Equal("graph_credential_failed", graph.Code);
        Assert.Contains("[redacted JWT]", graph.Message);
        Assert.DoesNotContain("eyJhbGciOiJSUzI1NiJ9", graph.Message);
    }

    [Fact]
    public async Task CredentialCollectionRefusesWrongTargetIncompleteDuplicateAndUnsafeRemovalWithoutWriting()
    {
        var options = Options("");
        using var rsa = RSA.Create(2048);
        using var replacementRsa = RSA.Create(2048);
        using var signer = new CertificateRequest("CN=signer", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var replacement = new CertificateRequest("CN=replacement", replacementRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
        var signerId = Guid.NewGuid();
        var original = JsonSerializer.SerializeToElement(AgentCertificateClient.PublicKey(signer, signerId));
        using var handler = new CloudHandler { BlueprintId = Guid.NewGuid().ToString(), Keys = [original] };
        using var http = new HttpClient(handler);
        var client = new AgentCertificateClient(http, options, new FixedCredential());
        var wrongTarget = await Assert.ThrowsAsync<ApiException>(() =>
            client.AddKeyAsync(signer, replacement, Guid.NewGuid(), default));
        Assert.Equal("graph_credential_conflict", wrongTarget.Code);
        handler.BlueprintId = options.BlueprintId;
        handler.Keys = [JsonSerializer.SerializeToElement(new { keyId = signerId, type = "AsymmetricX509Cert", usage = "Verify" })];
        await Assert.ThrowsAsync<ApiException>(() => client.AddKeyAsync(signer, replacement, Guid.NewGuid(), default));
        handler.Keys = [original, original];
        await Assert.ThrowsAsync<ApiException>(() => client.AddKeyAsync(signer, replacement, Guid.NewGuid(), default));
        handler.Keys = [original];
        await Assert.ThrowsAsync<ApiException>(() => client.AddKeyAsync(signer, replacement, signerId, default));
        await Assert.ThrowsAsync<ApiException>(() => client.RemoveKeyAsync(signer, signerId, default));
        Assert.Equal(0, handler.PatchRequests);
        Assert.Equal(original.GetRawText(), Assert.Single(handler.Keys).GetRawText());
    }

    [Fact]
    public async Task ModelCannotExecuteUnexpectedToolsOrChangeTheRequestedAsset()
    {
        using var handler = new CloudHandler();
        using var http = new HttpClient(handler);
        var agent = new FoundryAgentClient(http, Options(""), new FixedCredential());
        foreach (var mode in new[] { "bad-name", "bad-asset", "extra-tool", "no-answer", "upstream-failure" })
        {
            handler.Mode = mode;
            var calls = 0;
            var error = await Assert.ThrowsAsync<ApiException>(() => agent.RunAsync("P-103", () =>
            {
                calls++;
                return Task.FromResult<object>(new { token = 200 });
            }, default));
            Assert.Equal(502, error.StatusCode);
            Assert.Equal(mode == "no-answer" ? 1 : 0, calls);
        }
    }

    [Fact]
    public async Task PersistedRealIdentityLifecycleUsesBothTransportsAndFailsClosedOnGraphErrors()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"certboss-foundry-{Guid.NewGuid():N}");
        var authority = new CertificateAuthority(directory, "test-only-ca", TimeProvider.System);
        var service = new CertificateService(new JsonCertificateStore(Path.Combine(directory, "inventory.json")),
            authority, TimeProvider.System);
        FoundryRuntime? runtime = null;
        using var telemetry = new RequestTelemetry(false, "abc1234");
        using var serverCert = authority.GetServerCertificate();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, 0);
            k.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(tls =>
            {
                tls.ServerCertificate = serverCert;
                tls.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                tls.ClientCertificateValidation = (cert, _, _) => authority.ValidateClientCertificate(cert);
            }));
        });
        await using var app = builder.Build();
        app.MapGet("/maintenance/actions", () => Results.Ok(new { source = "test-token-api" }));
        app.MapGet("/maintenance/actions-mtls", async (HttpContext context) =>
        {
            var cert = await context.Connection.GetClientCertificateAsync();
            var record = cert is null ? null : await service.FindActiveByThumbprintAsync(Convert.ToHexString(SHA256.HashData(cert.RawData)));
            return record is not null && await runtime!.AllowsMtlsAsync(record, default)
                ? Results.Ok(new { source = "test-mtls-api" })
                : Results.StatusCode(403);
        });
        await app.StartAsync();
        try
        {
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
            var options = Options(directory) with
            {
                HttpPort = new Uri(addresses.Single(a => a.StartsWith("http:", StringComparison.Ordinal))).Port,
                MtlsPort = new Uri(addresses.Single(a => a.StartsWith("https:", StringComparison.Ordinal))).Port
            };
            using var handler = new CloudHandler { BlueprintId = options.BlueprintId };
            using var http = new HttpClient(handler);
            var entra = new AgentCertificateClient(http, options, new FixedCredential());
            var agent = new FoundryAgentClient(http, options, new FixedCredential());
            runtime = new FoundryRuntime(service, authority, entra, agent, options, NullLogger<FoundryRuntime>.Instance, telemetry);
            Assert.False(runtime.Owns("missing"));
            var issued = JsonSerializer.SerializeToElement(await runtime.IssueAsync(null, default), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var id = issued.GetProperty("credential").GetProperty("certificateId").GetString()!;
            var record = await service.GetAsync(id);
            using var bootstrapPublic = X509Certificate2.CreateFromPem(record.CertificatePem);
            handler.Keys.Add(JsonSerializer.SerializeToElement(AgentCertificateClient.PublicKey(bootstrapPublic,
                issued.GetProperty("credential").GetProperty("graphKeyId").GetGuid())));
            Assert.Equal(options.AgentIdentityId, record.Agent.AgentIdentityId);
            Assert.Equal(options.BlueprintId, record.Agent.AgentIdentityBlueprintId);
            Assert.False(await runtime.AllowsMtlsAsync(record, default));
            Assert.True(runtime.Owns(id));
            _ = await runtime.PublicCredentialAsync(id, default);
            var duplicate = await Assert.ThrowsAsync<ApiException>(() => runtime.IssueAsync(null, default));
            Assert.Equal("foundry_bootstrap_exists", duplicate.Code);
            await runtime.VerifyAsync(id, default);
            var lastKey = await Assert.ThrowsAsync<ApiException>(() =>
                runtime.RetireAsync(id, new RevokeCertificateRequest { Reason = "test_cleanup" }, default));
            Assert.Equal("replacement_required", lastKey.Code);
            Assert.Equal("issued", (await service.GetAsync(id)).Status);
            Assert.True(await runtime.AllowsMtlsAsync(record, default));
            Assert.False(await runtime.AllowsMtlsAsync(record with { Agent = record.Agent with { AgentIdentityId = "other" } }, default));
            var run = JsonSerializer.SerializeToElement(await runtime.InvokeAsync(new FoundryCallRequest(id, "P-103"), default));
            Assert.Contains("200", run.ToString());
            Assert.Equal(3, telemetry.Recent().Count);
            Assert.All(telemetry.Recent(), row => Assert.Equal("allowed", row.Outcome));
            Assert.Single(telemetry.Recent().Select(row => row.TraceId).Distinct());
            Assert.DoesNotContain("agent-token", JsonSerializer.Serialize(telemetry.Recent()));
            handler.GraphDenied = true;
            await Assert.ThrowsAsync<ApiException>(() => runtime.IssueAsync(id, default));
            var pendingState = JsonSerializer.SerializeToElement(await runtime.StatusAsync(default), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var newId = pendingState.GetProperty("credentials")[1].GetProperty("certificateId").GetString()!;
            await Assert.ThrowsAsync<ApiException>(() => runtime.RegisterAsync(newId, new FoundryRegistrationRequest(newId), default));
            await Assert.ThrowsAsync<ApiException>(() => runtime.RegisterAsync(newId, new FoundryRegistrationRequest(id), default));
            handler.GraphDenied = false;
            var registered = await runtime.RegisterAsync(newId, new FoundryRegistrationRequest(id), default);
            Assert.Equal("registered-awaiting-verification", registered.Registration);
            Assert.Equal(2, JsonSerializer.SerializeToElement(await runtime.StatusAsync(default)).GetProperty("credentials").GetArrayLength());
            await Assert.ThrowsAsync<ApiException>(() => runtime.RegisterAsync(newId, new FoundryRegistrationRequest(id), default));
            await runtime.VerifyAsync(newId, default);
            runtime = new FoundryRuntime(service, authority, entra, agent, options, NullLogger<FoundryRuntime>.Instance);
            Assert.True(runtime.Owns(id));
            handler.GraphDenied = true;
            await Assert.ThrowsAsync<ApiException>(() => runtime.RetireAsync(id, new RevokeCertificateRequest { Reason = "test_cleanup" }, default));
            Assert.Equal("retired", (await service.GetAsync(id)).Status);
            Assert.False(await runtime.AllowsMtlsAsync(record, default));
            handler.GraphDenied = false;
            await runtime.RetireAsync(id, new RevokeCertificateRequest { Reason = "test_cleanup" }, default);
            handler.TokenDenied = true;
            var denied = JsonSerializer.SerializeToElement(await runtime.InvokeAsync(new FoundryCallRequest(id, "P-103"), default));
            Assert.Contains("400", denied.ToString());
            Assert.Contains("403", denied.ToString());
            var limited = new FoundryRuntime(service, authority, entra, agent,
                options with { MonthlyCallLimit = 2 }, NullLogger<FoundryRuntime>.Instance);
            var limitError = await Assert.ThrowsAsync<ApiException>(() =>
                limited.InvokeAsync(new FoundryCallRequest(id, "P-103"), default));
            Assert.Equal(429, limitError.StatusCode);
            Assert.Equal("foundry_monthly_limit", limitError.Code);
            var usagePath = Path.Combine(directory, "foundry", "monthly-usage.json");
            File.WriteAllText(usagePath, JsonSerializer.Serialize(new FoundryMonthlyUsage("2020-01", 1000)));
            _ = await limited.InvokeAsync(new FoundryCallRequest(id, "P-103"), default);
            var usage = JsonSerializer.SerializeToElement(await limited.StatusAsync(default));
            Assert.Equal(1, usage.GetProperty("monthlyCallAttempts").GetInt32());
            File.WriteAllText(usagePath, JsonSerializer.Serialize(new FoundryMonthlyUsage("invalid", -1)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => limited.StatusAsync(default));
            File.Delete(usagePath);
            await Assert.ThrowsAsync<ApiException>(() => runtime.VerifyAsync(id, default));
            await Assert.ThrowsAsync<ApiException>(() => runtime.IssueAsync(id, default));
            await Assert.ThrowsAsync<ApiException>(() => runtime.RetireAsync(id, new RevokeCertificateRequest { Reason = "test_cleanup" }, default));
            await Assert.ThrowsAsync<ApiException>(() => runtime.PublicCredentialAsync("missing", default));
            await Assert.ThrowsAsync<ApiException>(() => runtime.InvokeAsync(new FoundryCallRequest(newId, "https://outside.invalid"), default));
            using var publicCert = X509Certificate2.CreateFromPem(record.CertificatePem);
            Assert.False(publicCert.HasPrivateKey);
            Assert.ThrowsAny<CryptographicException>(() => X509CertificateLoader.LoadPkcs12FromFile(
                Path.Combine(directory, "foundry", id + ".pfx"), "incorrect"));
            var disabled = new FoundryRuntime(service, authority, entra, agent, options with { Enabled = false }, NullLogger<FoundryRuntime>.Instance);
            Assert.False(disabled.Owns(id));
            Assert.False(await disabled.AllowsMtlsAsync(record, default));
            await Assert.ThrowsAsync<ApiException>(() => disabled.IssueAsync(null, default));
            _ = await disabled.StatusAsync(default);
        }
        finally
        {
            await app.StopAsync();
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task RecoveryEnrollmentRequiresAllPriorCertificatesInactiveAndNeverWritesGraph()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"certboss-recovery-{Guid.NewGuid():N}");
        try
        {
            var clock = new RecoveryClock();
            var authority = new CertificateAuthority(directory, "test-only-ca", TimeProvider.System);
            var service = new CertificateService(new JsonCertificateStore(Path.Combine(directory, "inventory.json")),
                authority, clock);
            var options = Options(directory);
            using var handler = new CloudHandler { BlueprintId = options.BlueprintId };
            using var http = new HttpClient(handler);
            var runtime = new FoundryRuntime(service, authority,
                new AgentCertificateClient(http, options, new FixedCredential()),
                new FoundryAgentClient(http, options, new FixedCredential()), options,
                NullLogger<FoundryRuntime>.Instance);
            var first = JsonSerializer.SerializeToElement(await runtime.IssueAsync(null, default),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var firstId = first.GetProperty("certificate").GetProperty("certificateId").GetString()!;
            var duplicate = await Assert.ThrowsAsync<ApiException>(() => runtime.IssueAsync(null, default));
            Assert.Equal("foundry_bootstrap_exists", duplicate.Code);
            clock.Now = DateTimeOffset.UtcNow.AddDays(31);
            var recovered = JsonSerializer.SerializeToElement(await runtime.IssueAsync(null, default),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.NotEqual(firstId, recovered.GetProperty("certificate").GetProperty("certificateId").GetString());
            Assert.Equal("pending-registration", recovered.GetProperty("credential").GetProperty("registration").GetString());
            Assert.Equal("expired", (await service.GetAsync(firstId)).Status);
            Assert.Equal(0, handler.PatchRequests);
            Assert.Empty(handler.Forms);
            handler.TokenDenied = true;
            var denied = JsonSerializer.SerializeToElement(
                await runtime.InvokeAsync(new FoundryCallRequest(firstId, "P-103"), default),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(400, denied.GetProperty("tool").GetProperty("token").GetProperty("statusCode").GetInt32());
            Assert.Equal(0, denied.GetProperty("tool").GetProperty("mtls").GetProperty("statusCode").GetInt32());
            Assert.Contains("no HTTP response",
                denied.GetProperty("tool").GetProperty("mtls").GetProperty("stage").GetString());
        }
        finally { if (Directory.Exists(directory)) { Directory.Delete(directory, true); } }
    }

    private sealed class RecoveryClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FixedCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new(requestContext.Scopes.Single() == "https://graph.microsoft.com/.default" ? "test-management-token" : "test-foundry-token",
                DateTimeOffset.UtcNow.AddHours(1));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class CloudHandler : HttpMessageHandler
    {
        public List<Dictionary<string, string>> Forms { get; } = [];
        public bool TokenDenied { get; set; }
        public bool GraphDenied { get; set; }
        public string Mode { get; set; } = "";
        public string BlueprintId { get; set; } = "";
        public List<JsonElement> Keys { get; set; } = [];
        public int ReadbackLag { get; set; }
        public string? ETag { get; set; }
        public int PatchRequests { get; private set; }
        private int _remainingLag;
        private JsonElement[]? _previousKeys;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var text = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
            if (request.RequestUri!.Host == "login.microsoftonline.com")
            {
                var form = text.Split('&').Select(pair => pair.Split('=', 2))
                    .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1]));
                Forms.Add(form);
                if (TokenDenied) { return Json(new { error = "invalid_client", error_codes = new[] { 700027 } }, 400); }
                return Json(new
                {
                    access_token = form["scope"].StartsWith("api://AzureADTokenExchange", StringComparison.Ordinal)
                    ? "exchange-token" : form["scope"].StartsWith("https://graph", StringComparison.Ordinal) ? "graph-token" : "agent-token"
                });
            }
            using var body = JsonDocument.Parse(text);
            if (request.RequestUri.Host == "graph.microsoft.com")
            {
                Assert.Contains("/applications/", request.RequestUri.AbsolutePath);
                if (GraphDenied)
                {
                    return Json(new
                    {
                        error = new
                        {
                            code = "Authorization_RequestDenied",
                            message = "Denied eyJhbGciOiJSUzI1NiJ9.eyJpc3MiOiJ0ZXN0LWNsaWVudCJ9.test-signature"
                        }
                    }, 403);
                }
                if (request.Method == HttpMethod.Get)
                {
                    var visibleKeys = _remainingLag > 0 && _previousKeys is not null ? _previousKeys : Keys.ToArray();
                    if (_remainingLag > 0) { _remainingLag--; }
                    var result = Json(new Dictionary<string, object>
                    {
                        ["@odata.type"] = "#microsoft.graph.agentIdentityBlueprint",
                        ["id"] = BlueprintId,
                        ["appId"] = BlueprintId,
                        ["keyCredentials"] = visibleKeys
                    });
                    if (ETag is not null) { result.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(ETag); }
                    return result;
                }
                Assert.Equal(HttpMethod.Patch, request.Method);
                Assert.EndsWith("/microsoft.graph.agentIdentityBlueprint", request.RequestUri.AbsolutePath);
                Assert.Equal("test-management-token", request.Headers.Authorization?.Parameter);
                Assert.Equal(ETag, request.Headers.IfMatch.SingleOrDefault()?.ToString());
                Assert.Single(body.RootElement.EnumerateObject());
                PatchRequests++;
                _previousKeys = Keys.ToArray();
                _remainingLag = ReadbackLag;
                Keys = body.RootElement.GetProperty("keyCredentials").EnumerateArray().Select(k => k.Clone()).ToList();
                return new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new StringContent("") };
            }
            if (Mode == "upstream-failure") { return Json(new { error = "unavailable" }, 503); }
            var final = body.RootElement.TryGetProperty("previous_response_id", out _);
            object[] output = final
                ? Mode == "no-answer" ? [] : [new { type = "message", content = new[] { new { type = "output_text", text = "Maintenance tool completed." } } }]
                : [new { type = "function_call", name = Mode == "bad-name" ? "unapproved" : "check_maintenance",
                    call_id = "call-test", arguments = JsonSerializer.Serialize(new { assetId = Mode == "bad-asset" ? "Q-100" : "P-103" }) }];
            if (!final && Mode == "extra-tool") { output = [.. output, output[0]]; }
            return Json(new { id = "response-test", output, usage = new { input_tokens = 100, output_tokens = 25 } });
        }

        private static HttpResponseMessage Json(object body, int status = 200) =>
            new((HttpStatusCode)status) { Content = JsonContent.Create(body) };
    }
}
