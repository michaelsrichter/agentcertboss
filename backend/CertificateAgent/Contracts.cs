namespace CertificateAgent;

// These public-only DTOs describe the PKI service's wire contract. There is no
// project reference to the CA, and the agent never loads the CA's signing key.
public sealed record CertificateOwner(string Name, string UseCase, string Reference);
public sealed record PublicCertificate(
    string CertificateId, string Status, string Subject, string ThumbprintSha256,
    string CertificatePem, string[] ChainPem, DateTimeOffset NotBefore,
    DateTimeOffset NotAfter, CertificateOwner Owner);
public sealed record AgentCredential(
    string CertificateId, Guid GraphKeyId, string Registration, string PfxBase64, string Password);
public sealed record CredentialState(AgentCredential[] Credentials, string Month, int Attempts);
public sealed record AgentCommand(
    string Operation, string? CertificateId = null, string AssetId = "P-103", string Flow = "both");
public sealed record FlowResult(
    int StatusCode, string Stage, string TraceId, string SpanId, string AzureMonitorUrl,
    string ResponseBody);
public sealed record AgentToolResult(
    string CertificateId, string AgentIdentityId, string BlueprintId, FlowResult? Token,
    FlowResult? Mtls, object Monitoring, bool SimulatedMaintenanceData = true);
public sealed record MaintenanceResponse(
    string AssetId, bool Authorized, DateTimeOffset MaintenanceWindowStart,
    DateTimeOffset MaintenanceWindowEnd, string RequiredAction, string Policy,
    string IdentityAssurance, string AuthenticationMode);
public sealed record ApiError(string Code, string Message, string CorrelationId);
public sealed class ApiException(int statusCode, string code, string message, int? upstreamStatusCode = null)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public int? UpstreamStatusCode { get; } = upstreamStatusCode;
}
