namespace CertificateAgent;

public sealed record AgentOptions(
    string TenantId, string AgentIdentityId, string BlueprintId, string BlueprintObjectId,
    string ApiAudience, string PkiAudience, string PkiUrl, string MaintenanceUrl,
    string ProjectEndpoint, string AgentName, string AgentVersion, string ModelDeployment,
    string VaultUrl, string StateSecret, string WorkspaceResourceId, string WorkspaceId,
    string HostingMode = "foundry-hosted-agent-framework", int MonthlyCallLimit = 1000)
{
    public static AgentOptions FromEnvironment()
    {
        string Value(string key, string fallback = "") => Environment.GetEnvironmentVariable(key) ?? fallback;
        var options = new AgentOptions(
            Value("CERTAGENT_TENANT_ID"), Value("CERTAGENT_ID"), Value("CERTAGENT_BLUEPRINT_ID"),
            Value("CERTAGENT_BLUEPRINT_OBJECT_ID"), Value("CERTAGENT_API_AUDIENCE"),
            Value("CERTAGENT_PKI_AUDIENCE"), Value("CERTAGENT_PKI_URL").TrimEnd('/'),
            Value("CERTAGENT_MAINTENANCE_URL").TrimEnd('/'),
            Value("AZURE_AI_PROJECT_ENDPOINT", Value("FOUNDRY_PROJECT_ENDPOINT")).TrimEnd('/'),
            Value("FOUNDRY_AGENT_NAME", Value("CERTAGENT_NAME", "certificate-agent")),
            Value("FOUNDRY_AGENT_VERSION", Value("CERTAGENT_VERSION", "1")),
            Value("AZURE_AI_MODEL_DEPLOYMENT_NAME"), Value("CERTAGENT_VAULT_URL"),
            Value("CERTAGENT_STATE_SECRET", "certificate-agent-state"),
            Value("CERTAGENT_WORKSPACE_RESOURCE_ID"), Value("CERT_MONITOR_WORKSPACE_ID"));
        foreach (var endpoint in new[] { options.PkiUrl, options.MaintenanceUrl, options.ProjectEndpoint, options.VaultUrl })
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            {
                throw new InvalidOperationException("Set each certificate-agent service address to its exact HTTPS endpoint.");
            }
        }
        return options;
    }
}
