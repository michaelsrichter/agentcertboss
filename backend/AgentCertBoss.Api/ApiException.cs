namespace AgentCertBoss.Api;

public sealed class ApiException(int statusCode, string code, string message, int? upstreamStatusCode = null) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public int? UpstreamStatusCode { get; } = upstreamStatusCode;
}
