# Private keys and passwords

A **private key** signs proof that a caller owns a certificate. The matching
**public certificate** can be shared. A **certificate authority (CA)** signs
public certificates. These are different secrets and different owners.

| Material | Owner and storage |
|---|---|
| CA signing key | AgentCertBoss only; existing encrypted CA file on persistent App Service storage |
| Client private key | Generated inside the Foundry .NET process; password-protected PFX inside the agent's exact Key Vault secret |
| Public client certificate | Generic PKI inventory, assigned Entra blueprint and agent runtime |
| Verified public mapping | Maintenance API storage; contains fingerprint, certificate ID and child ID, never a private key |
| Visitor password | Existing private Key Vault; each portal resolves its own authorized reference |

**PFX** means Personal Information Exchange, a certificate-and-key bundle.
Key Vault encrypts the stored agent state at rest. The runtime alone receives
read/write access to the exact `certificate-agent-state` secret; the portal,
maintenance target and CA do not receive that access. The protected state is
not placed in a Foundry session filesystem because session files can be
retrieved through the platform's Files API.

The new agent-only vault uses public HTTPS and Entra role checks. This is a
documented network gap: the existing issuer vault is private-only and is not
reachable from the default hosted sandbox. Public access does not mean
anonymous secret access. A production deployment should add supported Foundry
network isolation and private access before treating this as production PKI.

The private key is loaded only while signing an assertion or opening mTLS. It
is never sent to the CA, browser, model, code tour or request logger. The
connection string used for Azure Monitor selects its destination; managed
identity, not that string's instrumentation key, authorizes ingestion.

No Azure password, bearer token, signed assertion, PFX, private configuration
or Windows-protected password handoff belongs in public source. The operator's
local `.state` and `.artifacts` folders are ignored. Do not enable HTTP body,
header or model-content logging to debug authentication.
