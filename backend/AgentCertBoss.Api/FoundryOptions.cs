namespace AgentCertBoss.Api;

public sealed record FoundryOptions(bool Enabled, string ProjectEndpoint, string AgentName,
    string AgentVersion, string AgentIdentityId, string BlueprintId, string TenantId,
    string ApiAudience, string DataDirectory, string Password, int HttpPort, int MtlsPort,
    string RegistrationBlocker = "", int MonthlyCallLimit = 1000)
{
    public static FoundryOptions FromEnvironment(string dataDirectory, string password, int httpPort, int mtlsPort)
    {
        var enabled = Environment.GetEnvironmentVariable("FOUNDRY_ENABLED") == "1";
        string Value(string name) => Environment.GetEnvironmentVariable(name) ?? "";
        var limitText = Value("FOUNDRY_MONTHLY_CALL_LIMIT");
        var monthlyLimit = string.IsNullOrEmpty(limitText) ? 1000 :
            int.TryParse(limitText, out var parsed) && parsed is >= 1 and <= 1000 ? parsed :
            throw new InvalidOperationException("FOUNDRY_MONTHLY_CALL_LIMIT must be between 1 and 1000.");
        var options = new FoundryOptions(enabled, Value("FOUNDRY_PROJECT_ENDPOINT").TrimEnd('/'),
            Value("FOUNDRY_AGENT_NAME"), Value("FOUNDRY_AGENT_VERSION"),
            Value("ENTRA_ALLOWED_AGENT_ID"), Value("FOUNDRY_BLUEPRINT_ID"),
            Value("ENTRA_TENANT_ID"), Value("ENTRA_API_AUDIENCE"),
            dataDirectory, password, httpPort, mtlsPort, Value("FOUNDRY_REGISTRATION_BLOCKER"), monthlyLimit);
        if (enabled &&
            (!Uri.TryCreate(options.ProjectEndpoint, UriKind.Absolute, out var endpoint) ||
             endpoint.Scheme != "https" ||
             !endpoint.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase) ||
             !endpoint.AbsolutePath.StartsWith("/api/projects/", StringComparison.Ordinal) ||
             endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 ||
             !Guid.TryParse(options.AgentIdentityId, out _) ||
             !Guid.TryParse(options.BlueprintId, out _) ||
             !Guid.TryParse(options.TenantId, out _) ||
             !Guid.TryParse(options.ApiAudience, out _) ||
             string.IsNullOrWhiteSpace(options.AgentName) ||
             string.IsNullOrWhiteSpace(options.AgentVersion)))
        {
            throw new InvalidOperationException("Foundry requires a trusted project endpoint, agent name/version and real Entra agent, blueprint, tenant and API client IDs.");
        }
        return options;
    }
}
