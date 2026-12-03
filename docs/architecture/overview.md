# What this demo does

AgentCertBoss shows how a certificate can control an artificial intelligence
(AI) agent's access to a maintenance application programming interface (API).
An API is software that handles requests from other software. All maintenance
data in this demo is made up.

The demo issues short-lived certificates and records their public data and
changes. Rotation creates a replacement key. Overlap lets both keys work while
the agent switches. Inactive certificates are denied. The demo certificate
authority (CA), the service that signs certificates, is not for production use.

**Terms used below:** A runtime is the server code that runs the tool.
Microsoft Foundry hosts the model and agent instructions. Microsoft Entra
manages identities in a tenant, or organization directory. A parent blueprint
holds the public certificate; the child Agent ID names the agent asking for
access. Transport Layer Security (TLS) protects a connection. Mutual TLS
(mTLS) checks certificates on both sides.

## Three different views

| View | Purpose | Identity and proof |
|---|---|---|
| Certificates | Browse public inventory, download public certificates and retire credentials | Shared-password management; no private-key download |
| Agent demo | Scripted, predictable demonstration of real mTLS allow and denial | Synthetic IDs; keys held in memory |
| Foundry + Agent ID | Real Foundry prompt agent requests a bounded maintenance tool | Real Entra Agent ID and blueprint; registered certificate verified with token API and real mTLS HTTP 200 |

No real equipment is controlled. Public certificate data, safe tool results
and model token counts may be shown. The browser and the model never receive
the private key.

## Two workload authentication patterns

**Pattern A: certificate to token.** The server signs an assertion, a short-lived
proof that it holds the blueprint's private key. It requests a token using the
child's `fmi_path`, the field that selects the child. It exchanges that token
for the child's maintenance API token. The API checks who issued the token,
which API it is for, its signature, its expiry, and the caller's role and identity.

**Pattern B: direct mutual TLS.** The same certificate is presented on a real
loopback connection, which stays inside the server. The API checks the chain
of trusted issuers, valid dates, active records and verified runtime ownership.
No token replaces the TLS handshake, the setup step that checks the certificates.

Both paths succeeded in the fresh personal tenant. The former FDPO issuer
rejection remains historical evidence, not the current status. Failed checks
remain visibly denied; model invocation alone is not identity proof.

## Hosting and access

The site runs on one Linux B1 App Service in personal Richter Cloud 150Credit,
Central US. Visitors enter a shared password rather than an Entra account.
Key Vault stores passwords. It is private-only, reached through a virtual
network (VNet) and Private Link, Azure's private service connection.
This is a fresh, separately authorized deployment with no copied corporate keys.

Foundry uses project `certboss` inside dedicated account
`certboss-personal-foundry`, East US 2, in the same demo resource group. Its agent object model
creates a distinct Agent ID and blueprint on agent creation. A separate
legacy Agent Application is not required.

See the [diagrams](diagram.md), [code tour](../code-tour.md), and
[current limits](../operations/known-issues.md).
