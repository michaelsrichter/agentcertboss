using System.Net;
using System.Net.Sockets;
using AgentCertBoss.Api;

namespace AgentCertBoss.Tests;

public sealed class DemoRuntimeTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"certboss-runtime-{Guid.NewGuid():N}");
    private readonly CertificateAuthority _authority;
    private readonly CertificateService _service;
    private readonly DemoRuntime _runtime;

    public DemoRuntimeTests()
    {
        _authority = new CertificateAuthority(_directory, "runtime-tests-only", TimeProvider.System);
        _service = new CertificateService(new JsonCertificateStore(Path.Combine(_directory, "inventory.json")),
            _authority, TimeProvider.System);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var unusedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        _runtime = new DemoRuntime(_service, _authority, new DemoRuntimeOptions(true, unusedPort));
    }

    [Fact]
    public async Task RotationKeepsBothPrivateKeysAndResetRetiresOnlyOwnedCertificates()
    {
        var original = await _runtime.IssueAsync(null, default);
        var replacement = await _runtime.IssueAsync(original.CertificateId, default);
        Assert.Equal("demo-agent-not-entra", original.Agent.AgentIdentityId);
        Assert.NotEqual(original.ThumbprintSha256, replacement.ThumbprintSha256);
        Assert.True(_runtime.Owns(original.CertificateId));
        Assert.True(_runtime.Owns(replacement.CertificateId));
        Assert.Equal(2, (await _runtime.CredentialIdsAsync(default)).Length);
        Assert.NotNull(await _service.FindActiveByThumbprintAsync(original.ThumbprintSha256));

        await _service.RevokeAsync(original.CertificateId, new RevokeCertificateRequest { Reason = "key_compromise" });
        await _runtime.ResetAsync(default);
        Assert.Empty(await _runtime.CredentialIdsAsync(default));
        Assert.False(_runtime.Owns(original.CertificateId));
        Assert.Equal("revoked", (await _service.GetAsync(original.CertificateId)).Status);
        Assert.Equal("retired", (await _service.GetAsync(replacement.CertificateId)).Status);
    }

    [Fact]
    public async Task DisabledRuntimeDoesNotIssueCallOrReset()
    {
        using var disabled = new DemoRuntime(_service, _authority, new DemoRuntimeOptions(false, 18443));
        var issue = await Assert.ThrowsAsync<ApiException>(() => disabled.IssueAsync(null, default));
        var call = await Assert.ThrowsAsync<ApiException>(() => disabled.CallAsync(new DemoCallRequest("x", "P-103"), default));
        var reset = await Assert.ThrowsAsync<ApiException>(() => disabled.ResetAsync(default));
        Assert.Equal("demo_disabled", issue.Code);
        Assert.Equal(503, call.StatusCode);
        Assert.Equal(503, reset.StatusCode);
        Assert.Empty(await _service.ListAsync(null, null, null));
    }

    [Fact]
    public async Task UnknownKeysAndInvalidAssetsAreExplicitErrors()
    {
        var rotate = await Assert.ThrowsAsync<ApiException>(() => _runtime.IssueAsync("missing", default));
        var call = await Assert.ThrowsAsync<ApiException>(() => _runtime.CallAsync(new DemoCallRequest("missing", "P-103"), default));
        var invalid = await Assert.ThrowsAsync<ApiException>(() => _runtime.CallAsync(new DemoCallRequest("missing", "https://outside.invalid"), default));
        Assert.Equal(404, rotate.StatusCode);
        Assert.Equal("demo_key_not_found", call.Code);
        Assert.Equal("invalid_asset_id", invalid.Code);
    }

    [Fact]
    public async Task UnreachableTlsListenerIsNotReportedAsAnAuthorizationResult()
    {
        var issued = await _runtime.IssueAsync(null, default);
        var error = await Assert.ThrowsAsync<ApiException>(() =>
            _runtime.CallAsync(new DemoCallRequest(issued.CertificateId, "P-103"), default));
        Assert.Equal(502, error.StatusCode);
        Assert.Equal("mtls_connection_failed", error.Code);
    }

    [Fact]
    public async Task RuntimeQuotaIsNotClearedByReset()
    {
        for (var index = 0; index < 20; index++)
        {
            await _runtime.IssueAsync(null, default);
        }
        await _runtime.ResetAsync(default);
        var error = await Assert.ThrowsAsync<ApiException>(() => _runtime.IssueAsync(null, default));
        Assert.Equal(429, error.StatusCode);
        Assert.Equal("demo_limit", error.Code);
    }

    [Fact]
    public async Task ServerTrustDoesNotAcceptAClientCertificateOrAnotherAuthority()
    {
        using var server = _authority.GetServerCertificate();
        Assert.True(_authority.ValidateServerCertificate(server));
        var issued = await _runtime.IssueAsync(null, default);
        using var client = System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPem(issued.CertificatePem);
        Assert.False(_authority.ValidateServerCertificate(client));
        var otherDirectory = Path.Combine(_directory, "other");
        var other = new CertificateAuthority(otherDirectory, "other-tests-only", TimeProvider.System);
        using var otherServer = other.GetServerCertificate();
        Assert.False(_authority.ValidateServerCertificate(otherServer));
    }

    public void Dispose()
    {
        _runtime.Dispose();
        Directory.Delete(_directory, recursive: true);
    }
}
