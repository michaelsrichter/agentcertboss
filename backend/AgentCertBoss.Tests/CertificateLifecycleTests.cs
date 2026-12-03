using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentCertBoss.Api;

namespace AgentCertBoss.Tests;

public sealed class CertificateLifecycleTests : IDisposable
{
    private const string Name = "sample-workload";
    private const string Subject = $"CN={Name}";
    private const string San = "URI:urn:workload:sample";
    private readonly string _directory = Path.Combine(Directory.GetCurrentDirectory(), $".pki-test-{Guid.NewGuid():N}");
    private readonly CertificateAuthority _authority;
    private readonly CertificateService _service;

    public CertificateLifecycleTests()
    {
        _authority = new CertificateAuthority(_directory, "unit-test-passphrase", TimeProvider.System);
        _service = new CertificateService(
            new JsonCertificateStore(Path.Combine(_directory, "inventory.json")),
            _authority, TimeProvider.System);
    }

    [Theory]
    [InlineData("service")]
    [InlineData("device")]
    [InlineData("automation")]
    public async Task EnrollmentStoresOnlyPublicCertificateAndGenericOwner(string useCase)
    {
        var request = CreateRequest();
        request = request with { Owner = request.Owner with { UseCase = useCase } };
        var result = await _service.EnrollAsync(request);

        Assert.Equal("issued", result.Status);
        Assert.StartsWith("cert_", result.CertificateId);
        Assert.Equal(request.Owner, result.Owner);
        Assert.Equal(64, result.ThumbprintSha256.Length);
        var events = await _service.ListEventsAsync();
        Assert.Equal("sample-workload-id", Assert.Single(events).OwnerReference);
        Assert.Single(await _service.ListAsync("sample-workload-id", useCase, "issued"));
        Assert.Empty(await _service.ListAsync("different-reference", useCase, null));
        Assert.Empty(await _service.ListAsync(null, useCase == "device" ? "service" : "device", null));
        using var certificate = X509Certificate2.CreateFromPem(result.CertificatePem);
        Assert.False(certificate.HasPrivateKey);
        Assert.True(_authority.ValidateClientCertificate(certificate));
        Assert.DoesNotContain("PRIVATE KEY", await File.ReadAllTextAsync(Path.Combine(_directory, "inventory.json")));
    }

    [Fact]
    public async Task RenewalKeepsBothCertificatesActiveUntilTheCallerRetiresTheOldOne()
    {
        var original = await _service.EnrollAsync(CreateRequest());
        var renewed = await _service.RenewAsync(original.CertificateId, new CsrRenewalRequest
        {
            CsrBase64 = CreateCsr(),
            Reason = "scheduled_rotation"
        });

        Assert.Equal("renewed", renewed.Status);
        Assert.Equal(original.Owner, renewed.Owner);
        Assert.NotEqual(original.ThumbprintSha256, renewed.ThumbprintSha256);
        Assert.NotNull(await _service.FindActiveByThumbprintAsync(original.ThumbprintSha256));
        Assert.NotNull(await _service.FindActiveByThumbprintAsync(renewed.ThumbprintSha256));
        Assert.False(renewed.Metadata.ContainsKey("renewalReason"));
        await _service.RevokeAsync(original.CertificateId, new RevokeCertificateRequest { Reason = "superseded" });
        Assert.Null(await _service.FindActiveByThumbprintAsync(original.ThumbprintSha256));
        Assert.NotNull(await _service.FindActiveByThumbprintAsync(renewed.ThumbprintSha256));
    }

    [Fact]
    public async Task RenewalCannotReuseAKeyOrChangeTheOwnerSubject()
    {
        var request = CreateRequest();
        var original = await _service.EnrollAsync(request);
        var sameKey = await Assert.ThrowsAsync<ApiException>(() => _service.RenewAsync(
            original.CertificateId, new CsrRenewalRequest { CsrBase64 = request.CsrBase64, Reason = "key_rotation" }));
        Assert.Equal("key_reuse_not_allowed", sameKey.Code);
        var changedSubject = await Assert.ThrowsAsync<ApiException>(() => _service.RenewAsync(
            original.CertificateId, new CsrRenewalRequest
            {
                CsrBase64 = CreateCsr(subject: "CN=different-workload"),
                Subject = "CN=different-workload",
                Reason = "key_rotation"
            }));
        Assert.Equal("invalid_subject", changedSubject.Code);
        Assert.Single(await _service.ListAsync(null, null, null));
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
        var error = await Assert.ThrowsAsync<ApiException>(() => _service.RenewAsync(
            issued.CertificateId, new CsrRenewalRequest { CsrBase64 = CreateCsr(), Reason = "scheduled_rotation" }));
        Assert.Equal("certificate_inactive", error.Code);
    }

    [Fact]
    public async Task DownloadReturnsPublicPemOrDerAndRecordsTheEvent()
    {
        var issued = await _service.EnrollAsync(CreateRequest());
        var downloaded = await _service.DownloadAsync(issued.CertificateId, "pem", includeChain: true);
        var pem = System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(downloaded.ContentBase64));
        Assert.Equal(2, pem.Split("BEGIN CERTIFICATE", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("PRIVATE KEY", pem);
        var der = await _service.DownloadAsync(issued.CertificateId, "der", includeChain: false);
        using var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(der.ContentBase64));
        Assert.Equal(issued.ThumbprintSha1, certificate.Thumbprint);
        Assert.Equal("downloaded", (await _service.ListEventsAsync())[0].EventType);
        Assert.Equal("chain_format_unsupported", (await Assert.ThrowsAsync<ApiException>(() =>
            _service.DownloadAsync(issued.CertificateId, "der", true))).Code);
    }

    [Theory]
    [InlineData("environment", "production")]
    [InlineData("businessUnit", "Private")]
    [InlineData("workloadType", "worker")]
    [InlineData("notes", "person@example.test")]
    public async Task MetadataRejectsAnythingOutsideTheSafeEnums(string field, string value)
    {
        var error = await Assert.ThrowsAsync<ApiException>(() => _service.EnrollAsync(
            CreateRequest() with { Metadata = new() { [field] = value } }));
        Assert.Equal("invalid_metadata", error.Code);
    }

    [Theory]
    [InlineData("local-demo")]
    [InlineData("azure-demo")]
    [InlineData("test")]
    public async Task MetadataAcceptsOnlyTheDocumentedEnvironmentValues(string environment)
    {
        var result = await _service.EnrollAsync(CreateRequest() with
        {
            Metadata = new() { ["environment"] = environment, ["businessUnit"] = "Demo", ["workloadType"] = "device" }
        });
        Assert.Equal(environment, result.Metadata["environment"]);
    }

    [Fact]
    public async Task OwnerRequiresASupportedUseCaseAndANonIdentifyingReference()
    {
        var request = CreateRequest();
        foreach (var owner in new[]
        {
            request.Owner with { UseCase = "unknown" },
            request.Owner with { Reference = "" },
            request.Owner with { Reference = "person@example.test" },
            request.Owner with { Name = "person@example.test" }
        })
        {
            var error = await Assert.ThrowsAsync<ApiException>(() => _service.EnrollAsync(request with { Owner = owner }));
            Assert.Equal(400, error.StatusCode);
        }
    }

    [Fact]
    public async Task CsrMustHaveAValidSignatureMatchingSubjectKeySizeAndSignedNames()
    {
        var request = CreateRequest();
        var tampered = Convert.FromBase64String(request.CsrBase64);
        tampered[^1] ^= 1;
        var cases = new[]
        {
            (request with { CsrBase64 = Convert.ToBase64String(tampered) }, "invalid_csr"),
            (request with { CsrBase64 = CreateCsr(subject: "CN=other-workload") }, "subject_mismatch"),
            (request with { CsrBase64 = CreateCsr(keyLength: 1024) }, "invalid_key_length"),
            (request with { San = ["URI:urn:workload:other"] }, "san_mismatch"),
            (request with { San = [$"{San}/"] }, "san_mismatch"),
            (request with { San = [] }, "san_required"),
            (request with { CsrBase64 = "not-base64" }, "invalid_csr")
        };
        foreach (var (invalid, code) in cases)
        {
            var error = await Assert.ThrowsAsync<ApiException>(() => _service.EnrollAsync(invalid));
            Assert.Equal(code, error.Code);
        }
        Assert.Empty(await _service.ListAsync(null, null, null));
    }

    [Fact]
    public async Task IssuanceDoesNotTrustCaOrServerUsageRequestedByTheCaller()
    {
        var issued = await _service.EnrollAsync(CreateRequest() with { CsrBase64 = CreateCsr(requestExtraRights: true) });
        using var certificate = X509Certificate2.CreateFromPem(issued.CertificatePem);
        Assert.False(Assert.Single(certificate.Extensions.OfType<X509BasicConstraintsExtension>()).CertificateAuthority);
        var usage = Assert.Single(certificate.Extensions.OfType<X509KeyUsageExtension>()).KeyUsages;
        Assert.False(usage.HasFlag(X509KeyUsageFlags.KeyCertSign));
        var enhanced = Assert.Single(certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>());
        Assert.Equal("1.3.6.1.5.5.7.3.2", Assert.Single(enhanced.EnhancedKeyUsages.Cast<Oid>()).Value);
    }

    [Fact]
    public async Task ReloadingTheAuthorityPreservesTrustInExistingCertificates()
    {
        var issued = await _service.EnrollAsync(CreateRequest());
        var reloaded = new CertificateAuthority(_directory, "unit-test-passphrase", TimeProvider.System);
        using var certificate = X509Certificate2.CreateFromPem(issued.CertificatePem);
        Assert.Equal(_authority.GetCaCertificatePem(), reloaded.GetCaCertificatePem());
        Assert.True(reloaded.ValidateClientCertificate(certificate));
    }

    [Fact]
    public async Task UnmappedJsonFieldsAreIgnoredWithoutInventingAnOwner()
    {
        var issued = await _service.EnrollAsync(CreateRequest());
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var record = JsonSerializer.SerializeToNode(issued, options)!.AsObject();
        record.Remove("owner");
        record["agent"] = new JsonObject { ["name"] = "unmapped-field" };
        var state = new JsonObject { ["certificates"] = new JsonArray(record), ["events"] = new JsonArray() };
        await File.WriteAllTextAsync(Path.Combine(_directory, "inventory.json"), state.ToJsonString());

        var inventory = await _service.ListAsync(null, null, null);
        Assert.Equal("", Assert.Single(inventory).Owner.Name);
        Assert.Empty(await _service.ListAsync("sample-workload-id", null, null));
        Assert.DoesNotContain("\"agent\"", await File.ReadAllTextAsync(Path.Combine(_directory, "inventory.json")));
        var error = await Assert.ThrowsAsync<ApiException>(() => _service.RenewAsync(issued.CertificateId,
            new CsrRenewalRequest { CsrBase64 = CreateCsr(), Reason = "key_rotation" }));
        Assert.Equal("invalid_owner", error.Code);
    }

    [Fact]
    public async Task ExpirationUpdatesInventoryAndCannotBeRenewed()
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.UtcNow);
        var service = new CertificateService(new JsonCertificateStore(Path.Combine(_directory, "expiry.json")), _authority, clock);
        var issued = await service.EnrollAsync(CreateRequest());
        clock.Now = issued.NotAfter.AddSeconds(1);
        Assert.Equal("expired", (await service.GetAsync(issued.CertificateId)).Status);
        Assert.Null(await service.FindActiveByThumbprintAsync(issued.ThumbprintSha256));
        Assert.Equal("expired", (await service.ListEventsAsync())[0].EventType);
    }

    [Fact]
    public async Task RetirementDuringRenewalCannotCreateAnActiveReplacement()
    {
        var original = await _service.EnrollAsync(CreateRequest());
        var store = new RetireDuringRenewalStore(new CertificateState([original], []));
        var service = new CertificateService(store, _authority, TimeProvider.System);
        var error = await Assert.ThrowsAsync<ApiException>(() => service.RenewAsync(
            original.CertificateId, new CsrRenewalRequest { CsrBase64 = CreateCsr(), Reason = "key_rotation" }));
        Assert.Equal("certificate_inactive", error.Code);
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

    private sealed class AdjustableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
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
        Subject = Subject,
        San = [San],
        Owner = new CertificateOwner { Name = Name, UseCase = "service", Reference = "sample-workload-id" },
        Metadata = new() { ["environment"] = "local-demo", ["workloadType"] = "service" }
    };

    private static string CreateCsr(int keyLength = 2048, string subject = Subject, bool requestExtraRights = false)
    {
        using var key = RSA.Create(keyLength);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddUri(new Uri("urn:workload:sample"));
        request.CertificateExtensions.Add(san.Build());
        if (requestExtraRights)
        {
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
                new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        }
        return Convert.ToBase64String(request.CreateSigningRequest());
    }
}
