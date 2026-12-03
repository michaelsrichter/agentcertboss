using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;

namespace AgentCertBoss.Api;

public sealed class FoundryAgentClient(HttpClient client, FoundryOptions options, TokenCredential? credential = null)
{
    private readonly TokenCredential _credential = credential ??
        (!options.Enabled || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME"))
            ? new AzureCliCredential()
            : new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(
                Environment.GetEnvironmentVariable("FOUNDRY_CALLER_CLIENT_ID")
                    ?? throw new InvalidOperationException("Set FOUNDRY_CALLER_CLIENT_ID to the App Service managed identity client ID."))));

    public async Task<object> RunAsync(string asset, Func<Task<object>> tool, CancellationToken cancellationToken)
    {
        var first = await ResponseAsync(new
        {
            agent = new { name = options.AgentName, version = options.AgentVersion, type = "agent_reference" },
            input = $"Check the simulated maintenance actions for asset {asset}. Use check_maintenance exactly once.",
            max_output_tokens = 500
        }, cancellationToken);
        var calls = first.GetProperty("output").EnumerateArray()
            .Where(item => item.GetProperty("type").GetString() == "function_call").ToArray();
        if (calls.Length != 1 || calls[0].GetProperty("name").GetString() != "check_maintenance")
        {
            throw new ApiException(502, "unexpected_foundry_tool", "Foundry must request exactly one approved maintenance tool. No tool was executed.");
        }
        using var args = JsonDocument.Parse(calls[0].GetProperty("arguments").GetString() ?? "{}");
        if (args.RootElement.EnumerateObject().Count() != 1 ||
            !args.RootElement.TryGetProperty("assetId", out var assetId) ||
            assetId.ValueKind != JsonValueKind.String || assetId.GetString() != asset)
        {
            throw new ApiException(502, "unexpected_foundry_arguments", "Foundry requested an unexpected asset. No tool was executed.");
        }
        var result = await tool();
        var final = await ResponseAsync(new
        {
            agent = new { name = options.AgentName, version = options.AgentVersion, type = "agent_reference" },
            previous_response_id = first.GetProperty("id").GetString(),
            input = new[] { new { type = "function_call_output", call_id = calls[0].GetProperty("call_id").GetString(),
                output = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web)) } },
            tool_choice = "none",
            max_output_tokens = 600
        }, cancellationToken);
        var text = string.Join("\n", final.GetProperty("output").EnumerateArray()
            .Where(item => item.GetProperty("type").GetString() == "message")
            .SelectMany(item => item.GetProperty("content").EnumerateArray())
            .Where(item => item.GetProperty("type").GetString() == "output_text")
            .Select(item => item.GetProperty("text").GetString()));
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ApiException(502, "foundry_no_answer", "The maintenance tool ran, but Foundry did not return a final answer. Check the certificate inventory before retrying.");
        }
        return new
        {
            mode = "foundry-prompt-agent-certificate-tool",
            agentName = options.AgentName,
            agentVersion = options.AgentVersion,
            responseId = final.GetProperty("id").GetString(),
            toolCallId = calls[0].GetProperty("call_id").GetString(),
            answer = text,
            tool = result,
            usage = new { request = first.GetProperty("usage"), answer = final.GetProperty("usage") }
        };
    }

    private async Task<JsonElement> ResponseAsync(object body, CancellationToken cancellationToken)
    {
        var token = await _credential.GetTokenAsync(new TokenRequestContext(["https://ai.azure.com/.default"]), cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"{options.ProjectEndpoint}/openai/responses?api-version=2025-11-15-preview");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        request.Headers.Add("Foundry-Features", "AgentEndpoints=V1Preview");
        request.Content = JsonContent.Create(body);
        using var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ApiException(502, "foundry_call_failed",
                $"Foundry returned HTTP {(int)response.StatusCode}. Check the project endpoint, managed identity RBAC, model deployment, and service health.");
        }
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
    }
}
