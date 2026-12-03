# Services and their separate jobs

The certificate service and the agent application have different owners,
storage, identities, and websites. A resource existing in Azure does not prove
the hosted agent is active.

An **API**, or application programming interface, accepts software requests.
A **managed identity** is an Azure-managed sign-in for software. **Private
Link** gives an Azure service a private network entry. A **certificate
authority (CA)** signs public certificates.

## Hosting and security boundaries

This table describes the two-project design. Consult the current status and
operations notes for deployment proof and any platform blocker.

| Component | Job | Important boundary |
|---|---|---|
| Agent Cert Boss App Service | Generic CA API and green certificate console | No Foundry calls, directory mapping, Graph lifecycle, or consumer private keys |
| Certificate Agent Lab portal App Service | Purple portal and command forwarding | Not a substitute for the Foundry-hosted process |
| Separate target App Service | Remote maintenance API, deployed from the same second .NET project in target mode | Separate network host, not a third code project or user-facing portal |
| Foundry Agent Service hosted workload | Runs the .NET Microsoft Agent Framework agent and approved tool | Creates and uses the workload private key inside the hosted process |
| Agent-owned Key Vault secret | Protects a password-protected PFX and credential state at rest | One exact state secret; public-network vault with Entra role-based authorization; no session-file keys |
| CA-owned signing key and public inventory | Signs and records generic public certificates | Distinct from the consumer's private key |
| Chosen user-owned Entra blueprint and child Agent ID | Parent public credential; child maintenance API role | Explicitly assigned workload identity; does not replace Foundry's platform-managed credential |
| Microsoft Graph | Registers and removes the public parent credential | Permissions must be explicitly deployed; never granted by the UI |
| App Service TLS edge | Checks the client handshake and forwards its public certificate | Target performs strict chain, inventory, and mapping checks afterward |
| Configured model deployment | Writes an explanation using the approved tool result | No private keys, signed assertions, access tokens, or arbitrary target URLs |
| Application Insights and Log Analytics | Receive and query safe request traces | Small approved field set; no model or credential content |

The two website hosts share an operator-set password, but their host-only
cookies are independent. Workload API authentication does not depend on either
browser cookie.

There are exactly two production `.csproj` projects. The agent project is
deployed in three roles: Foundry runtime, portal App Service, and target App
Service. The portal and target reuse the existing B1 App Service plan, the
paid hosting pool. Sharing a plan does not merge hostnames, cookies, or roles.

The target site is `app-certagent-target-xdpj7n`. Its mTLS connection comes
from the hosted process. The purple portal does not ask browsers to present
client certificates.

## Separate PKI permissions

The generic PKI API's application ID URI, its token audience, is
`api://a49d52d8-9327-48a7-84c3-d6e837f6e491`.

- `Certificates.Manage` allows the hosted runtime to manage certificate
  lifecycle requests.
- `Certificates.Read` allows the target API to read issuer and inventory
  information without issuing or revoking certificates.

These are platform service permissions. They are separate from the chosen
child workload's `Maintenance.Execute` permission.

## Honest platform status

The agent's status response includes `hostingStatus` and `hostingMode`.
`active` means the runtime reports active; a new run is still needed for
current flow proof. `blocked` and `not-deployed` leave run controls disabled.

An App Service deployment, a configured model, or a created agent version is
not evidence of an active hosted container. Do not copy successful results
from the retired combined application into the new design's proof.

At the 3 December 2026 checkpoint, the compiled hosted deployment is still
in progress. The root `azure.yaml` describes hosted .NET 10 code with the
Invocations 2.0 protocol, not a prompt agent.

The operator resolved a deployment-client account mismatch by isolating azd
configuration with `AZD_CONFIG_DIR` and using the already-authenticated
personal Azure CLI context. No new login was needed. This fixes the
deployment client's context; it does not prove the container is running or
either authentication flow has passed.

## Network and operations limits

Flow A and Flow B leave the hosted process over the network. Flow B targets
the second app's certificate-checked endpoint, not a CA-host loopback listener.
The forwarded client-certificate header is trusted only behind the configured
App Service edge. It is not a general caller-provided identity claim.

The older private Key Vault cannot be reached from this hosted deployment.
The agent therefore uses a new public-network Key Vault with Microsoft
Entra role-based access control (RBAC), which grants rights to named identities.
Its protected PFX state lives in one exact secret. A public network endpoint
does not make the secret public: HTTPS and Entra authorization still apply.

**Network gap:** this vault does not meet the Private Link requirement.
Restrict identity access to the intended secret, keep credentials out of
session files and logs, and verify a supported private network path before
claiming private connectivity. Do not describe the old private vault as the
hosted agent's storage.

Exact-secret access, directory permissions, hosted capacity, target TLS
forwarding, and Azure Monitor ingestion still need deployed verification.
Unverified access remains a documented gap, not an implied success.
See [known issues](../operations/known-issues.md) and [costs](../cost/README.md).

## Official documentation and pricing

- [App Service overview](https://learn.microsoft.com/azure/app-service/overview)
  and [pricing](https://azure.microsoft.com/pricing/details/app-service/)
- [App Service client certificates](https://learn.microsoft.com/azure/app-service/app-service-web-configure-tls-mutual-auth)
- [Foundry hosted agents](https://learn.microsoft.com/azure/ai-foundry/agents/concepts/hosted-agents)
  and [Foundry pricing](https://azure.microsoft.com/pricing/details/ai-foundry/)
- [Microsoft Agent Framework](https://learn.microsoft.com/agent-framework/)
- [Key Vault overview](https://learn.microsoft.com/azure/key-vault/general/overview)
  and [pricing](https://azure.microsoft.com/pricing/details/key-vault/)
- [Entra Agent ID](https://learn.microsoft.com/entra/agent-id/)
  and [Microsoft Graph](https://learn.microsoft.com/graph/overview)
- [Private Link](https://learn.microsoft.com/azure/private-link/private-link-overview)
  and [pricing](https://azure.microsoft.com/pricing/details/private-link/)
- [Azure Monitor](https://learn.microsoft.com/azure/azure-monitor/overview)
  and [pricing](https://azure.microsoft.com/pricing/details/monitor/)
- [EJBCA](https://www.ejbca.org/) — product reference only; not connected
