# What this demo does

AgentCertBoss shows how a certificate can control an AI agent's access to a
synthetic maintenance API. It issues short-lived client certificates, records
their public data and lifecycle events, rotates keys with overlap, and denies
inactive certificates. It is a demonstration authority, not a production CA.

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

**Pattern A: certificate to token.** The server signs a blueprint client
assertion, requests a token with the child's `fmi_path`, and exchanges it for
a child Agent ID token for the maintenance API. The API validates its issuer,
audience, signature, expiry, role and allowed identity.

**Pattern B: direct mutual TLS.** The same certificate is presented on a real
loopback TLS connection. The API checks its chain, validity, active inventory
and verified runtime ownership. No token replaces that TLS handshake.

Both paths succeeded in the fresh personal tenant. The former FDPO issuer
rejection remains historical evidence, not the current status. Failed checks
remain visibly denied; model invocation alone is not identity proof.

## Hosting and access

The site runs on one Linux B1 App Service in personal Richter Cloud 150Credit,
Central US. Visitors enter a shared password rather than an Entra account.
Key Vault is private-only, reached through VNet integration and Private Link.
This is a fresh, separately authorized deployment with no copied corporate keys.

Foundry uses project `certboss` inside dedicated account
`certboss-personal-foundry`, East US 2, in the same demo resource group. Its agent object model
creates a distinct Agent ID and blueprint on agent creation. A separate
legacy Agent Application is not required.

See the [diagrams](diagram.md), [code tour](../code-tour.md), and
[current limits](../operations/known-issues.md).
