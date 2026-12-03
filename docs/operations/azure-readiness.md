# Azure deployment and migration evidence

This page records past deployment checks. It is not a live health report.
Use the website's agent workspace to test current access.

**Terms:** A tenant is an organization directory. An application programming
interface (API) handles software requests. Microsoft Graph manages directory
records. A certificate authority (CA) signs certificates. A Personal Information
Exchange (PFX) file bundles a certificate and private key. Mutual Transport
Layer Security (mTLS) checks certificates on both sides of a secure connection.
Loopback keeps that connection inside the server. A managed identity is an
Azure-managed identity used by the hosting server. UTC means Coordinated
Universal Time, used for monthly usage counts. A JSON Web Token (JWT) is a
signed message used here as proof of access.

Updated 29 October 2026. The latest user decision authorizes moving to the
personal USD 150-credit subscription if the demo is below USD 50/month.
The current planning estimate is USD 25-35/month before tax at light usage.
This supersedes the earlier corporate-only target.

## Current resources

| Item | Value |
|---|---|
| Subscription | Richter Cloud 150Credit, `fd38bfe4-1b60-405d-bff9-020f3ff54d88` |
| Separate personal tenant | `a695dc2e-a4da-48d4-98e6-a913170f30c0` |
| Resource group | `rg-certboss-personal-web` |
| Website | [AgentCertBoss](https://app-certboss-personal-xdpj7n.azurewebsites.net) |
| Hosting | Central US, Linux B1, one worker |
| Foundry resource | `certboss-personal-foundry`, East US 2 |
| Project / agent | `certboss` / `agentcertboss-maintenance-agent:1` |
| Model | GPT-4.1 mini `2025-04-14`, Global Standard capacity 5 |
| Child Agent ID | `9155d9f7-1d04-456b-a92d-9be9e7664872` |
| Parent blueprint | `03e793c6-eae3-40a5-b09b-43874bdc065c` |
| Maintenance API audience | `4fa5a946-e230-467d-8715-250a2e351c5d` |
| Visitor access | Shared password, no Entra visitor sign-in |
| Passwords | Private Key Vault, managed identity and Private Link |
| Persistent state | `/home/data/certboss`, single worker |

All personal demo services share one resource-group budget of USD 40.
The app also limits paid Foundry attempts to 1,000 per UTC calendar month,
persists that counter and counts failed attempts. Neither control guarantees
that Azure billing can never exceed USD 50. [Full estimate](../cost/README.md).

## Live certificate evidence

Graph confirmed specialized `agentIdentityBlueprint` and `agentIdentity`
types and the parent-child relationship. The owner's bootstrap registered
the fresh CA-issued public certificate and read back matching public bytes
and key ID. The private key stayed in an encrypted server PFX.

The first successful actual Foundry/tool/result run used
`resp_0b1d13e40c8dc8df006ae28cd42b8c819396ba89e6e4b65e7b`.
The tool's certificate-backed child-token API call and real loopback mTLS
call both returned HTTP 200. The model received safe results and produced
an answer; maintenance data was synthetic.

Operator-assisted replacement was also verified. Graph retained overlap,
the replacement passed the token API and real mTLS, and the owner removed
only the old public key. Read-back confirmed the replacement was preserved.
The old key subsequently returned Entra 401 `invalid_client` / `700027`,
with no maintenance token API call, and mTLS 403. Already-issued access tokens
were not claimed revoked.

The specialized `addKey` and `removeKey` action investigation returned
authorization errors. The supported credential-only blueprint PATCH alternative
subsequently completed a fresh automatic rotation, overlap and removal under the
same minimum Graph permission. Old-key fresh-token 401 and mTLS 403 were verified;
all remaining public keys were preserved. The explicit permission is retained
on the hosting managed identity only and is tenant-wide, not blueprint-scoped.
No broader role was added. [Evidence and limits](known-issues.md)
and [operator commands](deploy.md).

## Migration issues and handling

| Issue | Handling |
|---|---|
| Corporate trusted-CA policy blocked registration | Fresh authorized personal tenant, not a policy exception or corporate key transfer |
| New GPT-4o mini deployment rejected as deprecating | Provisioned supported GPT-4.1 mini |
| Two-turn inference too constrained at initial quota | Global Standard capacity 5; still usage-based, not reserved compute |
| App Service default app / slow cold start | Actual login-form readiness checks, restart, bounded 600-second startup allowance |
| Bicep fractional daily log target syntax | `json('0.05')` emits the valid ARM numeric value |
| Automatic Graph write authorization | Explicit failure and owner-assisted exact-key reconciliation |
| Default monitoring anomaly rule failed | Registered missing Microsoft.AlertsManagement provider and redeployed the exact monitoring template successfully |
| New credential uneven directory propagation | Actual 401 was displayed; a later fresh check passed both paths |

Final post-publication authentication response
`resp_0e91125e14b50496006ae2906be1b8819483896b969b8e5d74` returned
token API 200 and mTLS 200 for the latest verified credential. The public
shared-password smoke also passed login, anonymous denial, protected docs,
scripted mTLS allow/rotation/retirement denial and logout.

Corporate cutover cleanup is complete: `rg-certboss-web` no longer exists
in the corporate subscription. The shared `mrichter-agents` account in `ai`
remains healthy and untouched. Its historical project and directory objects
are retained; no second App Service demo is left running there.

## Historical corporate deployment

The prior site ran in MCAPS-mrichter, corporate FDPO, East US 2. The shared
`mrichter-agents` account in resource group `ai` hosted its dedicated `certboss`
project and agent version 2. Real model/function execution worked but the
corporate default application policy rejected the demo issuer.

That policy was not changed. Its trusted CA configuration names could not
be read because the operator received 403. A new Azure subscription in the
same tenant would not solve a tenant-level restriction.

An even earlier personal deployment was removed at the user's earlier
corporate-only request. The current personal group, CA, sessions, identities
and passwords are fresh. Historical region quota failures do not imply that
the present successful Central US deployment is unavailable.

## Remaining boundaries

Only the exact maintenance JWT route can skip the visitor cookie with a
validated workload token. The mTLS exception applies only to the loopback
TLS listener; forged identity headers do not bypass management login.

This is not external-agent mTLS ingress, a production CA/HSM, distributed
inventory, per-person administrative audit or unattended renewal. Public
docs show safe source excerpts, not credentials or private deployment state.
The current source license is MIT; no public repository was requested.
