# Why Foundry and Agent ID?

An assistant can choose which tool to request. It should not choose its own
permissions. This design keeps the model's behavior separate from the
identity checks protecting the tool.

**Verified in the personal deployment:** Foundry agent version 1 requested the
approved function; its tool used a blueprint-registered certificate to obtain
the child Agent ID token and call the maintenance API with HTTP 200. The same
certificate also passed real loopback mTLS with HTTP 200. Maintenance data
is synthetic; the model, directory identity, certificate and authentication
are real. [Evidence and remaining limits](../operations/known-issues.md).

## Concepts in plain language

**Microsoft Foundry** hosts the configured model and prompt agent. A prompt
agent combines instructions, a model and a set of tools. The application still
implements and authorizes each tool; managed hosting does not make a tool safe
automatically.

**Microsoft Entra Agent ID** gives an AI agent a directory identity. The
**blueprint** is its parent identity template; the **child Agent ID** identifies
the particular downstream caller. The API checks that caller instead of trusting
a name written in a prompt.

A **certificate** binds a public key to identity information. Its matching
**private key** proves ownership. Only the public certificate is registered
on the blueprint. The private key remains encrypted in the runtime.

## Benefits and responsibilities

| Concept | Benefit | Responsibility retained by the application |
|---|---|---|
| Managed prompt agent | No dedicated hosted-agent container or VM for this prompt loop | Bound tool names and arguments, handle failures, and observe actual model usage |
| Dedicated Foundry account and project | Clear resource ownership and demo billing scope | Configure access, keep filters enabled, and monitor costs |
| Blueprint certificate | No shared client secret in agent code; Entra verifies a private-key signature | Protect private keys, register public bytes, and verify real token acceptance |
| Distinct child Agent ID | Authorize one agent without allowing every agent | Check exact child identity, audience, role, issuer, signature and expiry |
| Rotation with overlap | Replace credentials without removing the only working key | Verify replacement before cutover; reconcile directory writes explicitly |
| API-side enforcement | Prompt text cannot grant permission or change the allowed identity | Reject unauthorized callers regardless of what the model says |
| Visible tool evidence | Visitors can distinguish real authentication from a fluent answer | Show safe IDs, HTTP stages and statuses, never tokens or private keys |

## The actual identity flow

The new Foundry object model creates the specialized blueprint and child
identity with the agent. This implementation uses agent API version
`2025-11-15-preview` and `AgentEndpoints=V1Preview`; no legacy agent publishing
resource is required.

The runtime signs an assertion with the registered certificate. Entra returns
T1 for the blueprint with `fmi_path` naming its child; T1 then authenticates
the child's request for T2, scoped to the maintenance API. The API validates
T2 independently. [Follow the exact code](../code-tour.md).

The earlier FDPO tenant rejected the demo issuer. Moving to a separately
authorized personal tenant resolved that restriction without changing corporate
policy or copying corporate keys. A subscription in the same tenant would not
have solved a tenant-wide issuer policy.

Automatic credential management was separately verified: the hosting identity
uses the documented blueprint PATCH API under the explicitly granted
`AgentIdentityBlueprint.AddRemoveCreds.All` permission. A replacement worked
during overlap, then automatic old-key removal produced fresh-token 401 and
mTLS 403. No broader Graph role or paid license was added.
The permission is credential-only but **tenant-wide**, not blueprint-scoped.
Deployment and UI do not grant it silently, and the child never receives it.
Bootstrap remains an operator step; no expiry scheduler is deployed.
See [deployment and reconciliation](../operations/deploy.md).

## Three identities, three jobs

| Identity | Job | Not equivalent to |
|---|---|---|
| Website visitor | Use the shared-password demo UI | An individually audited user or the agent |
| App Service managed identity | Read permitted Key Vault secrets, invoke Foundry and explicitly authorized credential-only Graph management | The child caller of the maintenance API |
| Child Agent ID | Call the API with its assigned `Maintenance.Execute` role | The blueprint or website visitor |

## Why keep both authentication paths?

**Entra tokens** give the API a directory caller, audience and role. A
downstream service receives a token rather than the certificate's private
key. Directory setup, consent and token-lifetime behavior still matter.

**Direct mTLS** proves certificate ownership during a TLS connection and
checks local inventory on each request. It demonstrates immediate local
retirement. This listener runs only on port 8443 inside the host; it is not
an external certificate gateway.

Success on one path does not prove the other. Removing a certificate stops
new tokens after propagation, not access tokens already issued. The demo
shows transport evidence separately from the model's final answer.

## Deliberate limits

This is not a production CA, HSM key store, distributed inventory or unattended
renewal service. One worker owns file-based state. All password holders share
demo permissions. Corporate-approved issuance and external-agent mTLS ingress
are future work. Costs are estimated, not capped by an Azure budget.

## Official reading

- [Microsoft Foundry](https://learn.microsoft.com/azure/ai-foundry/what-is-azure-ai-foundry)
- [Microsoft Entra Agent ID](https://learn.microsoft.com/entra/agent-id/)
- [Blueprint update and credential-only permissions](https://learn.microsoft.com/graph/api/agentidentityblueprint-update?view=graph-rest-1.0)
- [Architecture maps](diagram.md)
- [Cost planning](../cost/README.md)
