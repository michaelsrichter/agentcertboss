using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Azure.Core;
using CertificateAgent;
using Microsoft.IdentityModel.Tokens;

namespace CertificateAgent.Tests;

public sealed class AgentWorkloadTests
{
    [Fact]
    public async Task HostedKeyLifecycleCrossesGenericPkiAndGraphBoundariesWithoutReturningPrivateMaterial()
    {
        using var fixture = new Fixture();
        var first = await fixture.Enroll();
        Assert.Equal(0, fixture.Model.Calls);
        Assert.DoesNotContain(fixture.Options.AgentIdentityId, fixture.Cloud.EnrollmentBody!);
        Assert.DoesNotContain(fixture.Options.BlueprintId, fixture.Cloud.EnrollmentBody!);
        Assert.DoesNotContain("\"privateKey\"", fixture.Cloud.EnrollmentBody!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BEGIN PRIVATE KEY", fixture.Cloud.EnrollmentBody!);
        Assert.Contains("pfxBase64", fixture.Cloud.Secret!);
        var status = JsonSerializer.Serialize(await fixture.Workload.ExecuteAsync(new AgentCommand("status"), default));
        Assert.DoesNotContain("PfxBase64", status);
        Assert.DoesNotContain("Password", status);
        Assert.Contains("pending-registration", status);
        await fixture.Workload.ExecuteAsync(new AgentCommand("register", first), default);
        await fixture.Workload.ExecuteAsync(new AgentCommand("verify", first), default);
        Assert.True(fixture.Cloud.BindingActive);
        var result = JsonSerializer.SerializeToElement(await fixture.Workload.ExecuteAsync(new AgentCommand("run", first), default));
        var tool = result.GetProperty("tool");
        Assert.Equal(200, tool.GetProperty("Token").GetProperty("StatusCode").GetInt32());
        Assert.Equal(200, tool.GetProperty("Mtls").GetProperty("StatusCode").GetInt32());
        Assert.Equal(tool.GetProperty("Token").GetProperty("TraceId").GetString(), tool.GetProperty("Mtls").GetProperty("TraceId").GetString());
        Assert.NotEqual(tool.GetProperty("Token").GetProperty("SpanId").GetString(), tool.GetProperty("Mtls").GetProperty("SpanId").GetString());
        Assert.Contains("portal.azure.com", tool.GetProperty("Token").GetProperty("AzureMonitorUrl").GetString());
        Assert.Equal(1, fixture.Model.Calls);
        Assert.All(fixture.Telemetry.Recent(), row => Assert.Equal("allowed", row.Outcome));
        Assert.Equal(fixture.Options.AgentIdentityId, fixture.Cloud.TokenForms[0]["fmi_path"]);
        Assert.Equal("api://AzureADTokenExchange/.default", fixture.Cloud.TokenForms[0]["scope"]);
        Assert.Equal(fixture.Options.AgentIdentityId, fixture.Cloud.TokenForms[1]["client_id"]);
        Assert.Equal("exchange-token", fixture.Cloud.TokenForms[1]["client_assertion"]);

        var second = await fixture.Enroll(first);
        await fixture.Workload.ExecuteAsync(new AgentCommand("register", second), default);
        await fixture.Workload.ExecuteAsync(new AgentCommand("verify", second), default);
        Assert.Equal(2, fixture.Cloud.Keys.Count);
        await fixture.Workload.ExecuteAsync(new AgentCommand("retire", first), default);
        Assert.Single(fixture.Cloud.Keys);
        Assert.Equal("retired", fixture.Cloud.Records[first].Status);
        var denied = JsonSerializer.SerializeToElement(await fixture.Workload.ExecuteAsync(new AgentCommand("run", first), default));
        Assert.Equal(401, denied.GetProperty("tool").GetProperty("Token").GetProperty("StatusCode").GetInt32());
        Assert.Equal(403, denied.GetProperty("tool").GetProperty("Mtls").GetProperty("StatusCode").GetInt32());
    }

    [Fact]
    public async Task InvalidChoicesUnverifiedRotationAndMissingToolsDoNotBecomeSuccessfulEvidence()
    {
        using var fixture = new Fixture();
        var first = await fixture.Enroll();
        Assert.Equal("active_credential_exists", (await Assert.ThrowsAsync<ApiException>(() => fixture.Enroll())).Code);
        Assert.Equal("active_signer_required", (await Assert.ThrowsAsync<ApiException>(() => fixture.Enroll(first))).Code);
        Assert.Equal("replacement_required", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("retire", first), default))).Code);
        Assert.Equal("invalid_check", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("run", first, "P-103", "evil"), default))).Code);
        Assert.Equal(0, fixture.Model.Calls);
        fixture.Model.SkipTool = true;
        Assert.Equal("tool_not_called", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("run", first), default))).Code);
        Assert.Equal("request_failed", fixture.Telemetry.Recent()[0].Outcome);
        fixture.Model.SkipTool = false;
        fixture.Model.RepeatTool = true;
        Assert.Equal("unexpected_tool_repeat", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("run", first), default))).Code);
        Assert.Equal("credential_not_found", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("verify", "unknown"), default))).Code);
        Assert.Equal("unknown_operation", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("unknown"), default))).Code);
    }

    [Fact]
    public async Task GraphRejectsWrongBlueprintAndPreservesCredentialsWhenAWriteFails()
    {
        using var fixture = new Fixture();
        var first = await fixture.Enroll();
        fixture.Cloud.WrongBlueprint = true;
        Assert.Equal("graph_credential_conflict", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("register", first), default))).Code);
        Assert.Empty(fixture.Cloud.Keys);
        fixture.Cloud.WrongBlueprint = false;
        fixture.Cloud.FailGraphWrite = true;
        Assert.Equal("graph_credential_failed", (await Assert.ThrowsAsync<ApiException>(() =>
            fixture.Workload.ExecuteAsync(new AgentCommand("register", first), default))).Code);
        Assert.Empty(fixture.Cloud.Keys);
        Assert.Contains("pending-registration", fixture.Cloud.Secret!);
    }

    private sealed class Fixture : IDisposable
    {
        public AgentOptions Options { get; } = new(
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(), Guid.NewGuid().ToString(), "https://pki.test", "https://target.test",
            "https://foundry.test/api/projects/demo", "certificate-agent", "1", "configured-model",
            "https://vault.test", "certificate-agent-state",
            "/subscriptions/fd38bfe4-1b60-405d-bff9-020f3ff54d88/resourceGroups/demo/providers/Microsoft.OperationalInsights/workspaces/log-demo",
            Guid.NewGuid().ToString());
        public Cloud Cloud { get; }
        public RequestTelemetry Telemetry { get; } = new(false, "abc1234");
        public Reasoner Model { get; } = new();
        public AgentWorkload Workload { get; }
        private readonly HttpClient _http;
        public Fixture()
        {
            Cloud = new Cloud(Options);
            _http = new HttpClient(Cloud);
            var identity = new HostCredential();
            var pki = new PkiClient(_http, Options, identity);
            var vault = new CredentialVault(_http, Options, identity);
            var entra = new AgentCertificateClient(_http, Options, identity);
            Workload = new AgentWorkload(Options, pki, vault, entra, Telemetry, Model, identity, _http, Cloud);
        }
        public async Task<string> Enroll(string? previous = null)
        {
            var result = JsonSerializer.SerializeToElement(await Workload.ExecuteAsync(
                new AgentCommand(previous is null ? "enroll" : "renew", previous), default));
            return result.GetProperty("certificate").GetProperty("CertificateId").GetString()!;
        }
        public void Dispose() { _http.Dispose(); Telemetry.Dispose(); Cloud.Dispose(); }
    }

    private sealed class Reasoner : IAgentReasoner
    {
        public int Calls { get; private set; }
        public bool SkipTool { get; set; }
        public bool RepeatTool { get; set; }
        public async Task<string> RunAsync(Func<Task<AgentToolResult>> check, CancellationToken ct)
        {
            Calls++;
            if (!SkipTool) { _ = await check(); }
            if (RepeatTool) { _ = await check(); }
            return "Observed the selected checks.";
        }
    }

    private sealed class HostCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("hosting-service-token", DateTimeOffset.UtcNow.AddMinutes(10));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class Cloud : HttpMessageHandler, ICertificateTransport
    {
        private readonly AgentOptions _options;
        private readonly RSA _caKey = RSA.Create(2048);
        private readonly X509Certificate2 _ca;
        public string? Secret { get; private set; }
        public string? EnrollmentBody { get; private set; }
        public bool BindingActive { get; private set; }
        public bool WrongBlueprint { get; set; }
        public bool FailGraphWrite { get; set; }
        public Dictionary<string, PublicCertificate> Records { get; } = [];
        public List<JsonElement> Keys { get; private set; } = [];
        public List<Dictionary<string, string>> TokenForms { get; } = [];
        public Cloud(AgentOptions options)
        {
            _options = options;
            var request = new CertificateRequest("CN=Test CA", _caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            _ca = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var host = request.RequestUri!.Host;
            var path = request.RequestUri.AbsolutePath;
            if (host == "vault.test")
            {
                if (request.Method == HttpMethod.Get) { return Secret is null ? Json(new { }, 404) : Json(new { value = Secret }); }
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                Secret = json.RootElement.GetProperty("value").GetString();
                return Json(new { saved = true });
            }
            if (host == "pki.test")
            {
                if (request.Method == HttpMethod.Get)
                {
                    if (path == "/v1/issuer") { return Json(new { certificatePem = _ca.ExportCertificatePem() }); }
                    return path == "/v1/certificates" ? Json(Records.Values) : Json(Records[path.Split('/')[^1]]);
                }
                if (path.EndsWith("/revoke", StringComparison.Ordinal))
                {
                    var id = path.Split('/')[3];
                    return Json(Records[id] = Records[id] with { Status = "retired" });
                }
                EnrollmentBody = await request.Content!.ReadAsStringAsync(ct);
                using var input = JsonDocument.Parse(EnrollmentBody);
                var csr = CertificateRequest.LoadSigningRequest(
                    Convert.FromBase64String(input.RootElement.GetProperty("csrBase64").GetString()!), HashAlgorithmName.SHA256);
                using var certificate = csr.Create(_ca.SubjectName, X509SignatureGenerator.CreateForRSA(_caKey, RSASignaturePadding.Pkcs1),
                    DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(30), RandomNumberGenerator.GetBytes(16));
                var record = new PublicCertificate("cert_" + Guid.NewGuid().ToString("N"),
                    path.EndsWith("/renew", StringComparison.Ordinal) ? "renewed" : "issued",
                    csr.SubjectName.Name!, Convert.ToHexString(SHA256.HashData(certificate.RawData)), certificate.ExportCertificatePem(),
                    [_ca.ExportCertificatePem()], certificate.NotBefore.ToUniversalTime(), certificate.NotAfter.ToUniversalTime(),
                    new CertificateOwner("certificate-agent", "automation", "maintenance-workload"));
                Records[record.CertificateId] = record;
                return Json(record);
            }
            if (host == "graph.microsoft.com")
            {
                if (request.Method == HttpMethod.Patch)
                {
                    if (FailGraphWrite) { return Json(new { error = new { code = "Authorization_RequestDenied", message = "Denied." } }, 403); }
                    using var input = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                    Keys = input.RootElement.GetProperty("keyCredentials").EnumerateArray().Select(item => item.Clone()).ToList();
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                }
                return Json(new Dictionary<string, object>
                {
                    ["@odata.type"] = "#microsoft.graph.agentIdentityBlueprint",
                    ["id"] = WrongBlueprint ? "wrong" : _options.BlueprintObjectId,
                    ["appId"] = _options.BlueprintId,
                    ["keyCredentials"] = Keys
                });
            }
            if (host == "login.microsoftonline.com")
            {
                var raw = await request.Content!.ReadAsStringAsync(ct);
                var form = raw.Split('&').Select(piece => piece.Split('=', 2))
                    .ToDictionary(piece => Uri.UnescapeDataString(piece[0]), piece => Uri.UnescapeDataString(piece[1]));
                TokenForms.Add(form);
                if (form["client_id"] == _options.BlueprintId)
                {
                    var assertion = new JwtSecurityTokenHandler().ReadJwtToken(form["client_assertion"]);
                    var match = Keys.FirstOrDefault(item =>
                    {
                        using var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(item.GetProperty("key").GetString()!));
                        return Base64UrlEncoder.Encode(cert.GetCertHash()) == assertion.Header.X5t;
                    });
                    if (match.ValueKind == JsonValueKind.Undefined) { return Json(new { error = "invalid_client", error_codes = new[] { 700027 } }, 401); }
                    using var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(match.GetProperty("key").GetString()!));
                    new JwtSecurityTokenHandler().ValidateToken(form["client_assertion"], new TokenValidationParameters
                    {
                        ValidIssuer = _options.BlueprintId,
                        ValidAudience = request.RequestUri.ToString(),
                        IssuerSigningKey = new X509SecurityKey(certificate),
                        ValidateLifetime = true
                    }, out _);
                    return Json(new { access_token = "exchange-token" });
                }
                return Json(new { access_token = "child-workload-token" });
            }
            if (host == "target.test")
            {
                if (path == "/internal/bindings")
                {
                    using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                    BindingActive = body.RootElement.GetProperty("active").GetBoolean();
                }
                return Json(new { authorized = true });
            }
            throw new InvalidOperationException("Unexpected network target in deterministic test.");
        }
        public Task<(int Status, string Body)> CallAsync(X509Certificate2 certificate, string asset, CancellationToken ct)
        {
            Assert.True(certificate.HasPrivateKey);
            var thumbprint = Convert.ToHexString(SHA256.HashData(certificate.RawData));
            var allowed = Records.Values.Any(record => record.ThumbprintSha256 == thumbprint && record.Status is "issued" or "renewed");
            return Task.FromResult((allowed ? 200 : 403, "{\"synthetic\":true}"));
        }
        protected override void Dispose(bool disposing) { if (disposing) { _ca.Dispose(); _caKey.Dispose(); } base.Dispose(disposing); }
        private static HttpResponseMessage Json(object value, int status = 200) =>
            new((HttpStatusCode)status) { Content = JsonContent.Create(value) };
    }
}
