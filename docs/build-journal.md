# Build journal

This is a historical record, not a live health report. Later entries may
replace earlier conclusions. Keep the dates with the evidence when quoting it.

**Reading the technical entries:** An application programming interface (API)
handles software requests. Microsoft Graph manages directory records. GET
reads a record; PATCH updates it. A bearer token is a signed proof presented
for access. A managed identity is an Azure-managed identity used by the server.
A tenant is an organization directory. Mutual Transport Layer Security (mTLS)
checks certificates on both sides of a secure connection. A JSON Web Token
(JWT) is a signed message. UTC means Coordinated Universal Time. A certificate
authority (CA) signs certificates. A virtual network (VNet) and Private Link
provide a private service connection. HTML and SVG are web page and diagram
formats. A credential is a key or token used to prove identity.

## 2026-10-29 - automatic lifecycle completed with supported credential PATCH

Read-only probes established that both managed-identity and blueprint bearers
were accepted by Graph GET. The specialized key actions still returned 401;
the exact action-specific cause remains unproven. Microsoft's blueprint update
contract explicitly permits `keyCredentials` PATCH with the same credential-only
permission. Retained that grant on the hosting managed identity only and
implemented the documented route, preserving unrelated public keys.

The first successful PATCH had stale immediate read-back. Added bounded
read-only convergence polling, never automatic repeat of the mutation. Recovered
both exact pending credentials, then completed a fresh automatic rotation.
The old and new credentials both returned token API 200 and real mTLS 200.
Automatic retirement removed only the old Graph key; its fresh token request
then returned 401 and mTLS returned 403. A new read also reconciled the original
externally removed key. No broader Graph role, new resource or paid license
was added. The permission is tenant-wide; no directory-enforced blueprint scope
or distributed collection-write protection is claimed.

## 2026-10-29 - explicit Graph authorization investigation

Added guarded permission setup/read-back/rollback, separated the hosting
managed identity's Graph bearer from blueprint certificate proof, matched the
documented ten-minute proof lifetime, and added exact-pending-key registration
retry. Retirement now refuses the last verified active credential and signs
with a verified replacement. Tests exercise failed retries without issuing
more keys, permission separation, proof lifetime and JWT redaction.

The credential-only Graph grant was tested on the blueprint principal (still
403), then the hosting managed identity (401 `Authentication_MissingOrMalformed`,
even with the expected audience and permission claims). Both grants were
removed at that point. Automatic lifecycle was still blocked; no broader permissions were
granted. A post-rollback live Foundry run again returned token API 200 and mTLS
200. This historical action-path investigation was superseded by the successful
PATCH implementation above. Detailed evidence and recovery are in
[known issues](operations/known-issues.md).

In-place ZIP deployment exposed a running-worker/replaced-assembly mismatch;
a clean stop/deploy/start resolved it. Updated the HTML code tour, lifecycle
map, API reference and permission/runbook documentation.

## 2026-10-29 - personal credit deployment and live certificate proof

Moved to a fresh personal tenant under the user's conditional authorization.
Central US B1 and a dedicated East US 2 Foundry account share one resource-group
budget. Estimated light-use cost is USD 25-35/month; budgets are not hard caps.
Added a persistent 1,000-attempt UTC monthly model allowance, bounded outputs
and a 0.05 GB/day diagnostics target.

The real agent's public certificate was registered on its specialized blueprint.
Actual child-token API and same-certificate mTLS returned 200. Owner-assisted
replacement and old-key removal were verified; the old key returned fresh-token
401 and mTLS 403. At that stage automatic Graph key writes returned 403 without the
documented authorization and are not disguised as success.

Resolved deprecating GPT-4o mini deployment by using GPT-4.1 mini, slow App
Service startup by allowing bounded cold-start time, and the missing monitoring
provider by registering it and successfully retrying the exact alert template.
Documented uneven directory propagation and explicit operator reconciliation.
Deleted only the owned old corporate hosting group; shared Foundry is untouched.
Refreshed all current HTML documentation, diagrams, code tour and cost pages.

Optional running log of decisions, dead ends, and known gaps as the demo is
built — per
[`eps-demo-docs`](../.github/skills/eps-demo-docs/SKILL.md). Useful for
handing context to the next person (or the next Copilot session) picking up
the repo.

## 2026-10-22 - corporate Foundry and documentation

Deployed the shared-password site in corporate FDPO, removed the earlier
personal deployment, and complied with private-only Key Vault policy using
VNet integration and Private Link. Built the real managed Foundry prompt
agent and verified its distinct Entra Agent ID/blueprint with Graph.

The real public certificate registration failed with
`CredentialUntrustedIssuerAsPerAppPolicy`. Preserved the corporate policy,
recorded the exact blocker, and kept the credential pending and unauthorized.
Implemented and deterministically tested the certificate assertion, two-hop
token flow, bounded function execution, persisted key custody and fail-closed
Graph lifecycle paths. Live certificate-authenticated Agent ID success remains
blocked until a compliant issuer is available.

Published all Markdown docs as formatted HTML with four colorful local SVG
maps, source-extracted certificate code tour, benefits and cost pages.
The template baseline below is historical, not a statement of current scope.

## 2026-08-05 — template baseline

Imported the `eps-demo-*` skills and `AGENTS.md` from the `playlist` reference
repo and scaffolded this template's own guardrails (docs skeleton, bare
`infra/`, devcontainer, CI/deploy workflow skeletons, `/new-demo` bootstrap
prompt). See `docs/adr/` for the decisions made along the way, especially
[0004](adr/0004-stack-agnostic-template.md) on why no app or compute ships
with the template.
