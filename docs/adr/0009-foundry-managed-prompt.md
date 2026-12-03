# ADR 0009: Managed Foundry prompt agent with bounded certificate tool

This architecture decision record (ADR) explains why Foundry runs the model
while the app controls the tool. A prompt agent combines a model, instructions
and tools. An application programming interface (API) handles software requests.
A software development kit (SDK) is a library for calling a service.
Representational State Transfer (REST) is a common API design style.
A managed identity is an Azure-managed identity used by the server.
A tenant is an organization directory. Mutual Transport Layer Security (mTLS)
checks certificates on both sides of a secure connection.

- Status: Accepted; personal certificate flow and automatic Graph credential lifecycle verified.
- Date: 2026-10-22.

## Context

The original plan assumed that publishing a prompt agent would create a
separate Agent Application and distinct Entra identity. The deployed Foundry
API supports the newer agent object model: a newly created agent has its own
Agent ID and blueprint immediately. The existing corporate Foundry account
also has a suitable model deployment.

## Decision

Use a dedicated `certboss` project, now in the dedicated personal Foundry account,
with a managed prompt agent and exactly one client-side function tool. The
server implements the documented Responses protocol and validates the tool
name, count and requested asset before executing it.

The template ordinarily prefers Microsoft Agent Framework for **custom
orchestration**, the code that plans and coordinates agent steps. Here,
Foundry does that job. A small .NET REST adapter passes one approved tool
request and its result. It needs no second planner, hosted container or
preview SDK. This narrow exception is not a general recommendation to write
custom planners.

Use the web app's managed identity for Foundry invocation and, only with an
explicit administrator grant, the Graph management bearer. Use the
certificate on the real parent blueprint for child Agent ID maintenance
authentication. Keep the certificate private key encrypted on the server,
not in Foundry instructions or the browser. Bootstrap registration is an
operator action. Later key rolling uses separate managed-identity Graph
authorization and a fresh certificate-token precondition. The documented
blueprint credential PATCH uses `AgentIdentityBlueprint.AddRemoveCreds.All`,
retained only on the hosting identity. It is tenant-wide, not blueprint-scoped.
The specialized key-action route returned 401; the supported PATCH alternative
passed under the same least-privileged permission. No permission is granted
silently by deployment or UI. [Evidence and limits](../operations/known-issues.md).

## Consequences

The web app remains single-worker and the template `azd up` is not the
deployment path. Bicep and the subscription/tenant-guarded PowerShell helper deploy the
hosting environment. Model settings and prompt instructions are configuration.

FDPO rejected the demonstration issuer. The user subsequently authorized a
fresh personal tenant deployment below the USD 50 monthly planning target.
Its public certificate registration, child-token API and same-certificate mTLS
succeeded. Corporate policy was not changed. Automatic rotation, overlap,
removal and old-key denial were verified. Public-key collection updates preserve
existing keys and confirm read-back, but without an ETag they are not a
distributed transaction. Do not make concurrent operator/controller writes.

Sources:
[Foundry object-model migration](https://learn.microsoft.com/azure/foundry/agents/how-to/migrate-agent-applications),
[function calling](https://learn.microsoft.com/azure/foundry/agents/how-to/tools/function-calling),
[Agent ID token flow](https://learn.microsoft.com/entra/agent-id/autonomous-agent-authentication-authorization-flow).
