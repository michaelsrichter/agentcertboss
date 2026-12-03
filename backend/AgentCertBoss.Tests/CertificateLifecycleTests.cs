using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AgentCertBoss.Api;

namespace AgentCertBoss.Tests;

public sealed class CertificateLifecycleTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"agentcertboss-{Guid.NewGuid():N}");
    private readonly CertificateAuthority _authority;
    private readonly CertificateService _service;

    public CertificateLifecycleTests()
    {
        Directory.CreateDirectory(_directory);
        _authority = new CertificateAuthority(_directory, "unit-test-passphrase", TimeProvider.System);
        _service = new CertificateService(
            new JsonCertificateStore(Path.Combine(_directory, "inventory.json")),
            _authority,
            TimeProvider.System);
    }

    [Fact]
    public async Task EnrollmentStoresOnlyPublicCertificateAndMetadata()
    {
        var result = await _service.EnrollAsync(CreateRequest());

        Assert.Equal("issued", result.Status);
        Assert.StartsWith("cert_", result.CertificateId);
        Assert.Contains("BEGIN CERTIFICATE", result.CertificatePem);
        Assert.DoesNotContain("PRIVATE KEY", result.CertificatePem);
        Assert.Equal(64, result.ThumbprintSha256.Length);
        Assert.Single(await _service.ListEventsAsync());
        using var certificate = X509Certificate2.CreateFromPem(result.CertificatePem);
        Assert.True(_authority.ValidateClientCertificate(certificate));
    }

    [Fact]
    public async Task RenewalKeepsOldCertificateActiveUntilItIsRetired()
    {
        var original = await _service.EnrollAsync(CreateRequest());
        var renewed = await _service.RenewAsync(original.CertificateId, new CsrRenewalRequest
        {
            CsrBase64 = CreateCsr(),
            Subject = "CN=agentcertboss-maintenance-agent",
            San = ["URI:agentid://agentcertboss-maintenance-agent"],
            Reason = "scheduled_rotation"
        });

        Assert.Equal("renewed", renewed.Status);
        Assert.NotEqual(original.ThumbprintSha256, renewed.ThumbprintSha256);
        Assert.NotNull(await _service.FindActiveByThumbprintAsync(original.ThumbprintSha256));
        Assert.NotNull(await _service.FindActiveByThumbprintAsync(renewed.ThumbprintSha256));
    }

    [Fact]
    public async Task RevocationBlocksTheCertificateOnTheNextStatusCheck()
    {
        var issued = await _service.EnrollAsync(CreateRequest());
        var revoked = await _service.RevokeAsync(issued.CertificateId, new RevokeCertificateRequest
        {
            Reason = "key_compromise"
        });

        Assert.Equal("revoked", revoked.Status);
        Assert.Null(await _service.FindActiveByThumbprintAsync(issued.ThumbprintSha256));
        Assert.Equal("revoked", (await _service.GetAsync(issued.CertificateId)).Status);
    }

    [Fact]
    public async Task DownloadReturnsPublicPemAndRecordsTheEvent()
    {
        var issued = await _service.EnrollAsync(CreateRequest());
        var downloaded = await _service.DownloadAsync(issued.CertificateId, "pem", includeChain: true);
        var pem = System.Text.Encoding.ASCII.GetString(
            Convert.FromBase64String(downloaded.ContentBase64));

        Assert.Contains("BEGIN CERTIFICATE", pem);
        Assert.Equal(2, pem.Split("BEGIN CERTIFICATE", StringSplitOptions.None).Length - 1);
        Assert.Equal("downloaded", (await _service.ListEventsAsync())[0].EventType);
    }

    [Fact]
    public async Task EnrollmentRejectsEmailAddressInSponsorMetadata()
    {
        var request = CreateRequest() with
        {
            Agent = new AgentMetadata
            {
                AgentName = "agentcertboss-maintenance-agent",
                AgentIdentityId = "sample-agent-id",
                AgentIdentityBlueprintId = "sample-blueprint-id",
                Sponsor = "person@example.test"
            }
        };

        var exception = await Assert.ThrowsAsync<ApiException>(() => _service.EnrollAsync(request));

        Assert.Equal("personal_data_not_allowed", exception.Code);
    }

    [Fact]
    public void AgentCertificateMustChainToLocalCaAndIncludeClientAuthUsage()
    {
        using var validCertificate = _authority.CreateClientCertificate(
            CreateCsr(),
            "CN=agentcertboss-maintenance-agent",
            new CertificatePolicy(),
            ["URI:agentid://agentcertboss-maintenance-agent"]);
        using var unrelatedKey = RSA.Create(2048);
        var unrelatedRequest = new CertificateRequest(
            "CN=untrusted", unrelatedKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var unrelated = unrelatedRequest.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));

        Assert.True(_authority.ValidateClientCertificate(validCertificate));
        Assert.False(_authority.ValidateClientCertificate(unrelated));
    }

    [Fact]
    public async Task RetirementDuringRenewalCannotCreateAnActiveReplacement()
    {
        var original = await _service.EnrollAsync(CreateRequest());
        var store = new RetireDuringRenewalStore(new CertificateState([original], []));
        var service = new CertificateService(store, _authority, TimeProvider.System);
        var exception = await Assert.ThrowsAsync<ApiException>(() => service.RenewAsync(
            original.CertificateId,
            new CsrRenewalRequest
            {
                CsrBase64 = CreateCsr(),
                Subject = original.Subject,
                San = ["URI:agentid://agentcertboss-maintenance-agent"],
                Reason = "key_rotation"
            }));
        Assert.Equal("certificate_inactive", exception.Code);
        Assert.Single((await store.ReadAsync()).Certificates);
    }

    private sealed class RetireDuringRenewalStore(CertificateState state) : ICertificateStore
    {
        private int _updates;
        public Task<CertificateState> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(state);
        public Task<T> UpdateAsync<T>(
            Func<CertificateState, (CertificateState State, T Result)> update,
            CancellationToken cancellationToken = default)
        {
            if (++_updates == 2)
            {
                state = state with { Certificates = [state.Certificates[0] with { Status = "retired" }] };
            }
            var (next, result) = update(state);
            state = next;
            return Task.FromResult(result);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static CsrEnrollmentRequest CreateRequest() => new()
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
        Policy = new CertificatePolicy(),
        Metadata = new Dictionary<string, string>
        {
            ["environment"] = "local-demo",
            ["workloadType"] = "FoundryAgent"
        }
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
}
