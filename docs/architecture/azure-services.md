# Azure services and why they are here

The deployment uses **Richter Cloud 150Credit** in a separate personal tenant.
All Azure services below are in `rg-certboss-personal-web`; the website is
Central US and Foundry is East US 2.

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

Graph verifies the specialized identity types, parent relationship and public
certificate registration. Actual child-token API and same-certificate mTLS
calls returned 200. Automatic credential-only PATCH replacement and old-key
removal were verified, with an explicit tenant-wide credential-management
permission on the hosting identity only. Corporate issuer
rejection is historical and no corporate policy was changed.

No external-agent mTLS gateway, production CA/HSM, distributed inventory or
unattended renewal scheduler is provisioned. See [costs](../cost/README.md)
and [the recovery plan](../operations/known-issues.md).
