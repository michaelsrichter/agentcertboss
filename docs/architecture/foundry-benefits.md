# Why hosted code and Agent ID both matter

Foundry runs the agent's code. Entra tells the maintenance API which workload
is asking for access. The certificate service does neither job.

**Microsoft Agent Framework** is the .NET library used to build the agent and
its approved tool. **Foundry Agent Service** hosts that application process.
**Microsoft Entra Agent ID** supplies a directory identity. **Microsoft Graph**
manages directory records. An **API**, or application programming interface,
accepts requests from software.

## What Foundry contributes

The hosted .NET process owns key creation, certificate requests, protected
storage access, and tool execution. The portal only forwards commands. This
avoids a misleading design where a local website owns the key but calls a
remote model “a hosted agent.”

The model provides a short explanation of a made-up maintenance result.
The approved tool runs the security-sensitive work. Tool code, not model
prose, chooses the allowed target and the selected certificate.

The compiled implementation calls `.AsAIAgent` and `.RunAsync` in
`FrameworkReasoner.cs`. The root `azure.yaml` deploys .NET 10 hosted code
using Invocations 2.0, not a prompt-agent definition. The
[API inventory](../api/authentication-stack.md#compiled-runtime-and-package-versions)
records the tested preview package versions and dependency limits.

The configured agent and version are visible in technical details. Their
existence alone does not show the container is running. The status endpoint
reports active, blocked, or not deployed.

The live 3 December 2026 checks used `certificate-agent:3` with
`hostingMode=foundry-hosted-agent-framework` and `practiceModel=false`.
Hosted enrollment, registration, fresh verification, and both real access
flows passed. The version is recorded evidence, not a permanent deployment
setting. Later runs must read their returned runtime details.

## What Agent ID contributes

The chosen user-owned parent blueprint holds the public credential. The child identity is the
agent authorized for the maintenance API. These are distinct objects, not a
renamed ordinary application registration.

This workload pair is explicitly assigned to the hosted demo. Foundry's
generated platform blueprint credential stays platform-managed. Its private
certificate is not available for this flow, and this demo does not export or
replace it.

The private key signs the parent's short-lived assertion. Entra issues
parent token T1, then child token T2. The target checks T2 and the child's
role. Labels inside a certificate do not grant that role.

The agent app, not the generic CA, owns Graph registration and retirement.
Directory permissions are deployment decisions. No webpage silently grants them.

## What managed identity contributes

A **managed identity** is an Azure-managed identity that software uses without
keeping an Azure password. The runtime uses it to reach configured Azure
services, such as the model, protected storage, the PKI API, and monitoring.

That platform identity is not the selected workload certificate. A successful
model call cannot prove that a certificate-backed child token worked.

## What two flows teach

- Flow A exchanges proof of key possession for a child bearer token, a signed
  value presented to the API.
- Flow B proves possession of the same key during a separate network mTLS
  handshake. Mutual TLS checks certificates on both sides of the connection.
- Each has independent results and trace links. One success says nothing about
  the other flow.

The CA can also serve unrelated devices, services, and automation. Replacing
the agent app should not require changing its certificate policy.

## What this demo does not prove

The EJBCA integration is mocked. No production hardware key protection,
online certificate status service, or published revocation list is connected.
Maintenance data is simulated. Protected demo storage is not a complete
enterprise key-management design.

The recorded live checks include both successful flows, accepted replacement,
old-key rejection after retirement, and stored Azure Monitor spans.
The exact decoded per-flow link queries each returned one matching span.
A later browser check also returned 200 for both flows. See the
[recorded evidence](../telemetry/events.md#recorded-live-evidence-3-december-2026).
A new trace ID alone is still not stored proof.

The new Key Vault uses a public network endpoint because the old private
vault is unreachable from hosting. Entra roles still protect the exact state
secret, but the missing private path is a documented network gap.

The fixed log view exposes three approved request rows for a two-flow run.
It is not the whole platform trace: the tested browser trace also contained
one SDK tool-metadata span. Privacy claims must distinguish that broader
stored trace from the small website projection.

Official references:

- [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/)
- [Foundry hosted agents](https://learn.microsoft.com/azure/ai-foundry/agents/concepts/hosted-agents)
- [Entra Agent ID](https://learn.microsoft.com/entra/agent-id/)
- [Microsoft Graph](https://learn.microsoft.com/graph/overview)
- [Azure managed identities](https://learn.microsoft.com/entra/identity/managed-identities-azure-resources/overview)
