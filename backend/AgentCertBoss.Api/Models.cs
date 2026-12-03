namespace AgentCertBoss.Api;

public sealed record AgentMetadata
{
    public string AgentName { get; init; } = "";
    public string AgentIdentityId { get; init; } = "";
    public string AgentIdentityBlueprintId { get; init; } = "";
    public string Sponsor { get; init; } = "";
    public string? Owner { get; init; }
}

public sealed record CertificatePolicy
{
    public string Template { get; init; } = "EntraAgentClientAuth";
    public string KeyType { get; init; } = "RSA";
    public int KeyLength { get; init; } = 2048;
    public int ValidityDays { get; init; } = 30;
    public bool ExportablePrivateKey { get; init; }
}

public sealed record CsrEnrollmentRequest
{
    public string CsrBase64 { get; init; } = "";
    public string Subject { get; init; } = "";
    public string[] San { get; init; } = [];
    public AgentMetadata Agent { get; init; } = new();
    public CertificatePolicy Policy { get; init; } = new();
    public Dictionary<string, string> Metadata { get; init; } = [];
}

public sealed record CsrRenewalRequest
{
    public string CsrBase64 { get; init; } = "";
    public string Reason { get; init; } = "";
    public string? Subject { get; init; }
    public string[]? San { get; init; }
    public Dictionary<string, string> Metadata { get; init; } = [];
}

public sealed record RevokeCertificateRequest
{
    public string Reason { get; init; } = "";
    public string? Comment { get; init; }
}

public sealed record CertificateRecord
{
    public string CertificateId { get; init; } = "";
    public string Status { get; init; } = "";
    public string SerialNumber { get; init; } = "";
    public string Issuer { get; init; } = "";
    public string Subject { get; init; } = "";
    public string ThumbprintSha1 { get; init; } = "";
    public string ThumbprintSha256 { get; init; } = "";
    public string CertificatePem { get; init; } = "";
    public string[] ChainPem { get; init; } = [];
    public DateTimeOffset NotBefore { get; init; }
    public DateTimeOffset NotAfter { get; init; }
    public AgentMetadata Agent { get; init; } = new();
    public Dictionary<string, string> Metadata { get; init; } = [];
    public string? RevocationReason { get; init; }
    public string? RevocationComment { get; init; }
}

public sealed record CertificateEvent
{
    public DateTimeOffset Timestamp { get; init; }
    public string EventType { get; init; } = "";
    public string CertificateId { get; init; } = "";
    public string AgentIdentityId { get; init; } = "";
    public string Detail { get; init; } = "";
}

public sealed record CertificateDownloadResponse
{
    public string CertificateId { get; init; } = "";
    public string Format { get; init; } = "";
    public string ContentBase64 { get; init; } = "";
    public bool IncludeChain { get; init; }
}

public sealed record MaintenanceResponse
{
    public string AssetId { get; init; } = "";
    public bool Authorized { get; init; }
    public DateTimeOffset MaintenanceWindowStart { get; init; }
    public DateTimeOffset MaintenanceWindowEnd { get; init; }
    public string RequiredAction { get; init; } = "";
    public string Policy { get; init; } = "";
    public string IdentityAssurance { get; init; } = "";
    public string AuthenticationMode { get; init; } = "";
}

public sealed record ApiError(string Code, string Message, string CorrelationId);

public sealed record CertificateState(
    IReadOnlyList<CertificateRecord> Certificates,
    IReadOnlyList<CertificateEvent> Events)
{
    public static CertificateState Empty { get; } = new([], []);
}
