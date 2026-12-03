using Azure.AI.AgentServer.Invocations;

namespace CertificateAgent;

public sealed class CertificateInvocationHandler(AgentWorkload workload) : Azure.AI.AgentServer.Invocations.InvocationHandler
{
    public override async Task HandleAsync(
        HttpRequest request, HttpResponse response, InvocationContext context, CancellationToken cancellationToken)
    {
        var command = await request.ReadFromJsonAsync<AgentCommand>(cancellationToken) ??
            throw new ApiException(400, "command_required", "Choose a certificate-agent action.");
        var result = await workload.ExecuteAsync(command, cancellationToken);
        await response.WriteAsJsonAsync(result, cancellationToken);
    }
}
