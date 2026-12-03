using System.ComponentModel;
using Azure.AI.Projects;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace CertificateAgent;

public sealed class FrameworkReasoner(AgentOptions options, AIProjectClient client) : IAgentReasoner
{
    public async Task<string> RunAsync(Func<Task<AgentToolResult>> check, CancellationToken ct)
    {
        // The Agent Framework chooses and runs this C# tool inside Foundry.
        // Its closure fixes the chosen asset, flow and key. The model receives
        // public results, never a private key, PFX, assertion or bearer token.
        [Description("Run the selected certificate authentication checks exactly once. Return only observed evidence.")]
        Task<AgentToolResult> CheckMaintenance() => check();
        AIAgent agent = client.AsAIAgent(new ChatClientAgentOptions
        {
            Name = options.AgentName,
            ChatOptions = new ChatOptions
            {
                ModelId = options.ModelDeployment,
                MaxOutputTokens = 800,
                AllowMultipleToolCalls = false,
                Instructions = "Call CheckMaintenance exactly once. Explain its actual results in short, simple sentences. " +
                    "HTTP 200 means allowed. HTTP 401 or 403 means denied. Zero means no HTTP response, never HTTP 0. " +
                    "Do not invent a successful flow, trace, certificate or permission. Equipment data is synthetic.",
                Tools = [AIFunctionFactory.Create(CheckMaintenance)]
            }
        }, clientFactory: inner => new FunctionInvokingChatClient(inner)
        {
            // One model request chooses the tool; the second explains its
            // result. A looping or invalid tool request cannot spend forever.
            MaximumIterationsPerRequest = 2,
            MaximumConsecutiveErrorsPerRequest = 1,
            AllowConcurrentInvocation = false,
            TerminateOnUnknownCalls = true
        });
        var response = await agent.RunAsync("Run the selected maintenance access check.", cancellationToken: ct);
        if (string.IsNullOrWhiteSpace(response.Text))
        {
            throw new ApiException(502, "model_answer_missing", "The model returned no final answer. Read the actual flow evidence before retrying.");
        }
        return response.Text;
    }
}

