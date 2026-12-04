# Two projects, two owners

The certificate service signs public certificates. The agent application owns
the private key and decides how to use it. There are exactly two production
.NET projects. They provide separate websites, not tabs in one application.

A **certificate** is a signed public badge. Its matching **private key** proves
that a caller owns that badge. A **certificate authority (CA)** signs badges.
**Public key infrastructure (PKI)** means the system for issuing and checking them.
An **application programming interface (API)** accepts requests from software.

## 1. Agent Cert Boss: a generic certificate service

`backend/AgentCertBoss.Api` runs the green certificate console from
`frontend/src`. Its mock EJBCA service uses real demo signatures. It is not a
live EJBCA installation.

The service accepts a **certificate signing request (CSR)**, a signed request
that carries a public key. It checks a small policy, signs a public certificate,
and stores public inventory and lifecycle events. It supports services, devices,
and automation jobs equally.

The owner supplies a name, use case, and reference. For example, a device might
use `demo-sensor-01`. These labels do not grant application access. The CA knows
nothing about Foundry, agent identities, parent blueprints, Graph registration,
models, or maintenance tools.

The console accepts pasted public CSRs. It does not create, return, or store
consumer private keys. Owners can download public certificates and revoke them.
The external **Certificate consumer demo** link is just a link, not an API dependency.

## 2. Certificate Agent Lab: the certificate owner

`backend/CertificateAgent` serves the purple-and-amber website from
`frontend/agent`. It also contains the .NET **Microsoft Agent Framework**
workload built for **Foundry Agent Service** hosting. A hosted workload means the
agent's application code runs in the Foundry-managed process, not merely that
a website calls a model.

The portal forwards commands to the hosted workload. Inside that hosted
process, the owner creates the private key and CSR, calls the independent CA,
and protects the completed certificate bundle in a separate agent-owned
Key Vault secret. The new vault uses a public network endpoint and Entra
role-based authorization because the hosted process cannot reach the older
private vault. This is a documented private-network gap, not anonymous access.
It never uses an API-readable session filesystem. The CA
cannot recover the consumer key.

**Microsoft Entra Agent ID** gives the workload a directory identity.
Its **parent blueprint** holds the registered public certificate. The distinct
**child Agent ID** gets the maintenance API role. The agent app owns this
registration and mapping. The generic CA does not manage Microsoft Graph,
the service used to change directory records.

Foundry's platform-managed blueprint credential remains separate. It is not
exported or replaced. This demo explicitly assigns an existing user-owned
workload blueprint and child identity for the certificate-backed flows.

The second project has three deployment roles: the Foundry runtime, the
purple App Service portal, and a separate App Service target API. Both new
App Service sites reuse the existing B1 hosting plan. There are two user-facing
websites. The target is a third network host, not a third code project or
an extra portal.

## Same certificate, two separate access checks

- **Flow A — tokens:** the private key signs an assertion, a short-lived proof.
  Entra issues parent token T1 and then child token T2. A remote maintenance API
  checks T2's signature, issuer, audience, dates, child identity, and required role.
- **Flow B — network mutual TLS:** the same private key proves ownership during
  a remote certificate-checked connection. **Transport Layer Security (TLS)**
  protects the connection. **Mutual TLS (mTLS)** checks certificates on both
  sides. The target App Service terminates TLS and forwards the client certificate. The
  target checks the issuer chain, dates, live inventory, and verified identity mapping.

The browser opens the portal, not the client-certificate target. The hosted
process makes the mTLS request. Visitors are not asked to choose a browser certificate.

The maintenance data is simulated. Authentication results must come from the
actual selected flow. A model-written answer cannot grant access or replace evidence.

## Show state, not assumptions

`GET /v1/agent/status` reports `active`, `blocked`, or `not-deployed`, plus
`hostingMode`. The website enables run controls only when the configured
Foundry-hosted Agent Framework runtime reports active.

A running website, an existing model, a created agent version, or an old
successful demo does not prove that the new hosted process is deployed.
Live verification on 3 December 2026 went further: Foundry
`certificate-agent:3` reported `foundry-hosted-agent-framework` with
`practiceModel=false`. Hosted enrollment, public-key registration, fresh
verification, and both real access flows passed. That is the version recorded
for these checks, not a permanent “latest version.”

The first hosted run returned HTTP 200 for Flow A and network mTLS Flow B.
The exact Azure Monitor link queries each returned one stored flow span.
A replacement was then registered and verified. After retirement, the old
key's fresh token request returned 401 and its mTLS call returned 403.
A later browser run of the replacement returned 200 for both flows.
See the [recorded runs and trace IDs](../telemetry/events.md#recorded-live-evidence-3-december-2026).

The UI shows returned flow outcomes, trace IDs, and Azure Monitor links
separately from the model's answer. A trace ID alone does not prove cloud storage.

The two hosts use the same operator-provided website password, but have
independent host-only cookies. End-user sign-in, Azure's managed runtime
identity, and the workload certificate have different jobs.

Expected portal addresses are
`https://app-certboss-personal-xdpj7n.azurewebsites.net` and
`https://app-certagent-personal-xdpj7n.azurewebsites.net`. The separate
maintenance target is
`https://app-certagent-target-xdpj7n.azurewebsites.net`.
These addresses describe configuration, not proof of a successful deployment.

The live browser review covered desktop and 320-pixel phone layouts in light
and dark mode. Twelve screenshots showed no horizontal overflow or script
errors. The browser's two per-flow link addresses and whole-run link matched
the returned URLs. A public `X-ARR-ClientCert` header without a TLS
private-key proof was separately rejected by the target with HTTP 401.

Nine legacy consumer-key and manifest files from the combined app were removed
from the CA runtime folder after a protected backup and exact-file checks.
No client private-key files remained there at inspection. The CA's own
signing key is separate. See the [cleanup boundary](../code-tour.md#5-the-hosted-owner-protects-the-completed-credential).

See the [system map](diagram.md), [data flow](data-flow.md),
[code tour](../code-tour.md), and [boundary decision](../adr/0011-two-project-boundary.md).
