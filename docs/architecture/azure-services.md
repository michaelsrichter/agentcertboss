# Azure services and why they are here

The deployment uses **Richter Cloud 150Credit** in a separate personal tenant.
All Azure services below are in `rg-certboss-personal-web`; the website is
Central US and Foundry is East US 2.

**How to read the table:** App Service runs the website and tool code. A worker
is one running copy of that server. Key Vault stores passwords. A managed
identity is an Azure-managed identity that lets the server call services without
keeping an Azure password. Foundry hosts the model and agent instructions.

**Technical terms:** A certificate authority (CA) signs certificates. A Personal
Information Exchange (PFX) file holds a certificate and private key. A virtual
network (VNet) and Private Link provide a private connection. Domain Name System
(DNS) resolves service names to network addresses. An application programming
interface (API) accepts software requests. Mutual Transport Layer Security
(mTLS) checks certificates on both sides of a secure connection. A hardware
security module (HSM) protects keys in dedicated hardware. Model tokens are
pieces of text used to measure model charges.

| Component | Resource or location | Purpose and boundary |
|---|---|---|
| App Service Linux B1 | `app-certboss-personal-xdpj7n` | Public shared-password website, certificate service and tool runtime; one worker |
| Persistent App Service storage | `/home/data/certboss` | Public inventory, encrypted demo CA, encrypted Foundry PFX and session keys |
| User-assigned managed identity | Web app identity | Reads private Key Vault passwords and invokes the dedicated Foundry project; not the child Agent ID |
| Key Vault | `kv-certboss-p-xdpj7nhm` | CA and shared website passwords; public network access disabled |
| VNet integration and Private Link | Demo resource group | Private connection from B1 to Key Vault; private DNS resolves the vault |
| Application Insights and Log Analytics | Demo resource group | Diagnostics; 0.05 GB/day ingestion target, not a hard billing guarantee; no secrets deliberately logged |
| Budget | Demo resource group | USD 40 monthly alert including dedicated Foundry; not a spending cap |
| Microsoft Foundry | `certboss-personal-foundry` | Dedicated model/agent platform; `certboss` project |
| Foundry prompt agent | `agentcertboss-maintenance-agent`, version 1 | Requests the approved synthetic maintenance function; no hosted-agent container |
| Model deployment | Dedicated GPT-4.1 mini in `config/models.json` | Pay-per-token Global Standard; not reserved throughput |
| Entra Agent ID and blueprint | Foundry-generated distinct objects | Child agent authorization and parent authentication; not an ordinary app registration renamed as an agent |
| Maintenance API app registration | Dedicated resource audience and `Maintenance.Execute` role | Represents the API, not the agent; the child Agent ID has its narrowly scoped app role |

## Verified and remaining limits

Microsoft Graph manages directory records. Its read-back checks confirmed the
identity types, parent relationship and public certificate registration.
Both access paths returned 200. Automatic replacement and old-key removal
used Graph's PATCH update. The hosting identity alone has the required
credential-management permission. It covers the whole tenant, or organization
directory, not just this blueprint. The corporate issuer rejection is
historical; no corporate policy was changed.

No external-agent mTLS gateway, production CA/HSM, distributed inventory or
unattended renewal scheduler is provisioned. See [costs](../cost/README.md)
and [the recovery plan](../operations/known-issues.md).
