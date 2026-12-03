# AgentCertBoss + Microsoft Entra Agent ID Certificate Management PoC

Date: 2026-10-13

## Executive summary

Build a proof of concept that shows AgentCertBoss-style certificate lifecycle management as the automation layer for Microsoft Entra Agent ID credentials. The demo creates a prompt agent in Microsoft Foundry, publishes it so it receives a distinct Microsoft Entra Agent ID, issues a short-lived X.509 certificate through a mock AgentCertBoss Certificate Management API, registers the public certificate with the agent identity blueprint by API, and demonstrates two certificate-based authentication paths: (1) certificate assertion to Entra for token-based API access and (2) direct mTLS certificate authentication to the API.

The core message for the demo: as enterprises create thousands of AI agents, agent identities become another high-volume machine identity estate. A certificate manager such as AgentCertBoss can provide policy, issuance, renewal, revocation, inventory, metadata, and audit around those agent credentials instead of leaving certificate lifecycle as a manual Entra portal task.

Implementation constraint: the demo build must start from `https://github.com/mcaps-us/eps-demos-template`, use the skills and scaffolding included in that template, and be delivered in a public repository under `github.com/michaelsrichter`.

## Recommended demo story

**Scenario:** "Autonomous maintenance agent for regulated infrastructure."

A Foundry agent is asked to check a protected maintenance API before initiating an action against a simulated device or service. The demo first calls the API using an Entra access token obtained through a certificate-backed Agent ID flow, then calls a direct mTLS endpoint using the same AgentCertBoss-governed certificate lifecycle. When the certificate nears expiry, the mock service rotates it by API and both paths continue without manual intervention.

This is more compelling than a generic weather/API demo because it connects three buyer-relevant issues:

1. AI agents need non-human identity governance.
2. Certificates remain a preferred high-assurance credential where secrets are not acceptable.
3. Certificate lifecycle must be automated at agent scale.

## Repository and delivery constraints

1. Source repository must be `https://github.com/mcaps-us/eps-demos-template`.
2. The build should use the template's included skills/scaffolding rather than creating a fresh standalone structure.
3. The final demo repository must live under `github.com/michaelsrichter` and be set to public visibility.
4. Because the repo is public, never commit tenant-specific secrets, internal-only identifiers, or private environment metadata.
5. Delivery must be headless-first: provisioning, configuration, and demo execution should use APIs, Bicep, az CLI, GitHub CLI, and scripts only (no browser or portal dependency in the required path).

## Certificate authentication patterns in scope

This spec intentionally demonstrates both certificate-based approaches:

| Pattern | What the certificate authenticates to | What the protected API trusts | Revocation behavior |
| --- | --- | --- | --- |
| Pattern A: Certificate assertion to Entra token | Microsoft Entra token endpoint (blueprint client assertion). | Entra JWT access token (`iss`, `aud`, signature, roles/agent identity claims). | Revoke in AgentCertBoss and remove/disable cert credential in Entra Graph to block new tokens. Already-issued tokens can remain valid until expiry. |
| Pattern B: Direct mTLS client certificate | API or gateway TLS handshake using the same certificate that is also registered on the agent identity blueprint. | Client certificate chain and status (CRL/OCSP or status cache). | Revoke in AgentCertBoss and status checks can block calls immediately, subject to cache/refresh timing. |

## Important technical nuance

In Foundry + Entra Agent ID, the credential is associated with the **agent identity blueprint**, which is the parent object authorized to impersonate its child agent identities. The runtime flow then issues tokens for the specific **agent identity**. For demo narration, it is fine to say "the agent gets a certificate-backed identity," but the implementation should be precise:

- Foundry creates/provisions an agent identity blueprint and agent identity.
- The certificate credential is registered on the blueprint application (`keyCredentials`).
- The blueprint uses the certificate to request an exchange token and impersonate the child agent identity.
- The child agent identity receives a downstream resource token for the protected API.

Foundry production guidance prefers managed identity federation where possible. This PoC intentionally uses certificate credentials because it is demonstrating AgentCertBoss certificate lifecycle value.

## Credential placement and trust model

Pattern A (certificate assertion to Entra token) and Pattern B (direct mTLS) share the same issuance and inventory lifecycle, but their trust points differ.

### Pattern A trust model: certificate assertion to Entra token

In Pattern A, **the protected API does not validate the agent certificate directly**. The API trusts Microsoft Entra-issued JWT access tokens. The certificate is used earlier in the chain to prove the agent identity blueprint to Entra.

| Item | Where it lives | Purpose |
| --- | --- | --- |
| Public certificate | Registered on the Entra agent identity blueprint through Microsoft Graph `keyCredentials`. | Lets Entra validate certificate-signed client assertions from the blueprint credential holder. |
| Private key | Generated and retained by the certificate automation/runtime auth component; production-like storage should be Azure Key Vault, HSM, or another protected key store. For local demo, use an encrypted PFX outside the repo. | Signs the client assertion used to authenticate the blueprint to Entra. |
| Foundry agent definition | Foundry project / published agent application. | Contains instructions and tool configuration; it should not contain raw private key material. |
| Protected API | API host / MCP server. | Validates Entra JWT issuer, audience, signature, expiry, tenant, and app role or allowed agent identity claims. |
| Mock AgentCertBoss | Mock certificate management service. | Issues, inventories, renews, and revokes/retires certificate records; revocation should trigger Graph credential removal for Entra enforcement. |

Trust chain:

1. The runtime auth component signs a client assertion with the private key.
2. Microsoft Entra validates that signature against the public certificate registered on the agent identity blueprint.
3. Entra issues a token for the child agent identity and the target API audience.
4. The protected API validates the Entra token, not the AgentCertBoss-issued certificate.
5. The API authorizes the call if the token has the expected audience plus role/agent identity.

Revoking a certificate in AgentCertBoss alone is not enough for immediate Entra enforcement. The PoC should model a lifecycle event where AgentCertBoss revocation or retirement triggers automation to remove or disable the certificate credential on the agent identity blueprint through Microsoft Graph. Already-issued Entra tokens may remain valid until expiry, so the demo should use short token lifetimes or clearly explain that revocation blocks new token acquisition after the Graph credential update.

### Pattern B trust model: direct mTLS certificate authentication

In Pattern B, the runtime auth component presents the same client certificate that is registered on the agent identity blueprint directly to the protected API or API gateway during TLS handshake. The API trusts certificate chain validation plus revocation and status checks.

| Item | Where it lives | Purpose |
| --- | --- | --- |
| Public certificate | Registered on the Entra agent identity blueprint and presented by the runtime auth component during TLS handshake. Optionally pinned by thumbprint in API policy. | Proves direct client identity to API/gateway while preserving linkage to agent identity governance. |
| Private key | Generated and retained by the certificate automation/runtime auth component; production-like storage should be Azure Key Vault, HSM, or another protected key store. For local demo, use an encrypted PFX outside the repo. | Proves possession during TLS handshake and signs mTLS challenge material. |
| Foundry agent definition | Foundry project / published agent application. | Contains tool instructions only; no private key material. |
| Protected API or gateway | API host or front-door gateway. | Validates mTLS client cert chain and cert status before allowing endpoint access. |
| Mock AgentCertBoss | Mock certificate management service. | Issues, inventories, renews, and revokes/retires certificate records used by mTLS clients. |

Pattern B trust chain:

1. Runtime auth component opens TLS connection and presents the same certificate used in blueprint registration.
2. API/gateway validates certificate chain and checks cert status (CRL/OCSP/status cache).
3. API authorizes request based on cert identity mapping (for example thumbprint, subject, SAN, or mapped agent ID metadata) that links back to the published agent identity.

Pattern B revocation behavior is usually faster than Pattern A token revocation because the certificate is evaluated at connection time. Enforcement timing still depends on cache refresh intervals and status endpoint reachability.

### How this differs from managed identity and client secrets

This comparison applies to the Entra token lane (Pattern A), where the certificate is used to authenticate to Entra.

| Pattern | Credential proof to Entra | Lifecycle owner | Why choose it / avoid it |
| --- | --- | --- | --- |
| Managed identity / federated identity credential | Azure-managed token exchanged through FIC. | Azure platform. | Best production default for Azure-hosted Foundry agents because no private key or secret is customer-managed. It does not demonstrate AgentCertBoss certificate lifecycle value. |
| AgentCertBoss-managed certificate | Certificate-signed client assertion validated by Entra against the blueprint's public cert. | AgentCertBoss policy + automation; private key stays in secure runtime/key store. | Best for demonstrating governed machine identity certificates, hybrid/non-Azure agent runtimes, external CA policy, approval, renewal, revocation, inventory, and audit. |
| Client secret | Shared password string. | App owner or automation team. | Simple for local dev, but weak story for production because secrets are copyable, harder to attest, and less aligned with certificate lifecycle governance. |

## Demo architecture

See `architecture-sequence.mmd` for the sequence diagram and `mock-agentcertboss-openapi.yaml` for the mock Certificate Management API contract.

Components:

| Component | Purpose |
| --- | --- |
| Microsoft Foundry Agent Service | Creates and runs the agent; publishing creates a distinct Entra Agent ID and blueprint. |
| Microsoft Entra Agent ID | Governs agent identities, blueprints, token exchange, audit, and downstream API access. |
| Mock AgentCertBoss Certificate Management API | Simulates API-driven certificate enrollment, inventory, renewal, and revocation. |
| Certificate automation / runtime auth service | Generates key pair + CSR, calls mock AgentCertBoss, registers the public certificate with Microsoft Graph, stores the private key securely, and signs certificate-backed client assertions when tokens are requested. |
| Protected demo API / MCP server | Exposes both a token-auth endpoint (Pattern A) and an mTLS endpoint (Pattern B), returning privileged data/actions only to authorized agent identity callers. |
| Optional API gateway policy | Enforces mTLS client certificate chain checks and status checks before forwarding to API handlers. |
| Optional Key Vault | Stores private key/PFX for the certificate automation/runtime auth component in a production-like variant. |

## Recommended end-to-end flow

1. **Create the agent in Foundry.** Create a prompt agent named `agentcertboss-maintenance-agent`.
2. **Publish the agent.** Publishing gives the demo agent a distinct agent identity and blueprint rather than using the shared project identity.
3. **Discover identity IDs.** Capture the `agentIdentityId` and `agentIdentityBlueprintId` from the Foundry resource JSON view or Graph APIs.
4. **Issue certificate by API.** The certificate automation service generates a key pair and CSR, then calls the mock AgentCertBoss API: `POST /v1/certificates/enroll/csr`.
5. **Track metadata.** The mock AgentCertBoss service records metadata such as agent name, blueprint ID, agent identity ID, sponsor, owner, environment, expiry, thumbprint, and target API.
6. **Register certificate to Agent ID blueprint.** The automation service registers the public certificate on the blueprint through Microsoft Graph `keyCredentials` / `addKey` APIs. No portal upload and no private key upload to Entra.
7. **Assign downstream permission.** Assign the protected API app role, or equivalent authorization, to the agent identity service principal.
8. **Wire both certificate auth paths.**
   - Pattern A: route the tool/API call through runtime auth that signs the blueprint client assertion, gets an Entra token, and calls the token-auth endpoint.
   - Pattern B: route the tool/API call through runtime auth that presents the same client certificate already registered on the blueprint directly to the mTLS endpoint.
9. **Invoke Pattern A.** Ask the agent to perform the maintenance check through the Entra token path and show API authorization from token claims.
10. **Invoke Pattern B.** Ask the agent to perform the same check through the direct mTLS path and show API authorization from certificate identity mapping.
11. **Rotate and revoke.** Trigger certificate renewal, verify both paths with the new cert, then retire/revoke the old cert. For Pattern A, remove old cert from Graph to block new token acquisition. For Pattern B, show cert status check denial for revoked cert.
12. **Show audit.** Show certificate inventory and event log from mock AgentCertBoss, plus Entra sign-in/audit entries for Pattern A where available.

## What to build for the PoC

### Phase 1 - local mock and dual certificate auth demo

Goal: prove certificate lifecycle automation and both protected API auth paths without needing external vendor access.

- Bootstrap from `mcaps-us/eps-demos-template` into a new public repository under `github.com/michaelsrichter`.
- Mock AgentCertBoss service with:
  - CSR enrollment
  - certificate inventory
  - renewal
  - revocation
  - audit/event log
- Certificate automation script with:
  - key pair generation
  - CSR generation
  - mock AgentCertBoss enrollment call
  - Graph registration of public certificate
  - optional private key/PFX storage
- Protected API with:
  - token-auth endpoint with Entra JWT validation
  - app role / allowed-agent check for Pattern A
  - mTLS endpoint with certificate chain plus cert status check for Pattern B
- Demo runner with:
  - "bootstrap identity credential"
  - "invoke agent/API via Pattern A token path"
  - "invoke agent/API via Pattern B mTLS path"
  - "rotate and revoke certificate"

### Phase 2 - Foundry-integrated demo

Goal: make it visibly an AI agent demo rather than an identity-only demo.

- Create a Foundry prompt agent as the default runtime.
- Publish it to create a distinct agent identity and blueprint.
- Add an MCP server, A2A endpoint, or hosted-agent tool path that calls the certificate-backed runtime auth component before calling the protected API.
- Add two callable tools or routes from the agent:
  - Pattern A tool using token auth from Entra
  - Pattern B tool using direct mTLS
- Optionally add a second Foundry-native `agentic-identity` connection as a baseline comparison; note that this uses Foundry/Entra managed identity federation rather than the AgentCertBoss-issued certificate.
- Configure the agent instructions to call both certificate-backed paths and report the auth mode.
- Demonstrate success/failure by changing certificate and role state:
  - Certificate active: both paths succeed.
  - Certificate removed from Graph: Pattern A fails to get new token.
  - Certificate revoked in status check path: Pattern B call fails.
  - New certificate registered: both paths succeed again.

### Phase 3 - External certificate manager integration upgrade

Goal: replace the mock with a production certificate manager if/when access is available.

- Swap mock endpoints for production enrollment/recover/download APIs or EJBCA REST/ACME endpoints.
- Preserve the same automation boundary and Entra Graph registration logic.
- Compare production manager capabilities against the mock:
  - approval workflows
  - enrollment patterns/templates
  - CA connectors
  - certificate store/orchestrator jobs
  - expiration/key-rotation alerts
  - inventory/reporting

## Demo options and tradeoffs

| Option | Description | Pros | Cons | Recommendation |
| --- | --- | --- | --- | --- |
| **A. Foundry Agent ID + certificate on blueprint + Entra-protected API** | Use certificate as blueprint credential; agent gets app-only token for a custom API/MCP server. | Best alignment to Agent ID governance, audit, Foundry tool auth, and certificate lifecycle story. | Requires Agent ID Graph permissions and careful explanation that cert is on blueprint. | **Recommended Pattern A lane.** |
| B. Hosted agent with sidecar using certificate client credential | Agent container calls local auth sidecar; sidecar uses cert credential to acquire tokens. | Very demoable; agent code never sees credential; good for non-Microsoft agent pattern. | Less "Foundry-managed" than native prompt-agent identity flow. | Good fallback or extension. |
| **C. Direct mTLS from agent to API/device gateway** | API validates client cert directly instead of Entra token. | Easy to understand for security or hardware audiences and proves direct cert trust. | Foundry MCP identity integration is token-oriented so direct mTLS usually needs hosted agent or custom tool path. | **Recommended Pattern B lane.** |
| D. ACME-style issuance | Mock or EJBCA ACME endpoint issues cert. | Familiar certificate automation pattern and strong standards alignment. | ACME is less natural for Entra app certificate credential registration and may over-focus on web TLS. | Mention as future option, not first demo. |
| E. Regular Entra app registration instead of Agent ID | Use standard app registration certificate credential to call API. | Fastest to build and easiest to validate. | Misses the Agent ID value proposition and governance angle. | Only use as a fallback if Agent ID access blocks the build. |

## Success criteria

- A certificate is issued through an API call, not uploaded manually.
- The public certificate is registered to the agent identity blueprint through Microsoft Graph, not the portal.
- The private key is never committed to source code and is stored in a secure location in the production-like path.
- The agent successfully calls a protected API using Pattern A (Entra token backed by certificate credential) and Pattern B (direct mTLS certificate auth).
- Pattern A and Pattern B use the same certificate thumbprint, and that thumbprint matches the blueprint `keyCredentials` registration.
- Certificate renewal is demonstrated with overlap: new certificate works before the old one is removed.
- Revocation behavior is shown for both paths: Graph removal blocks new Pattern A tokens and cert status check blocks Pattern B mTLS calls.
- The mock AgentCertBoss console/log can show: issued certificate, owner/sponsor metadata, thumbprint, expiry, renewal event, revocation/removal event.

## Risks and mitigations

| Risk | Mitigation |
| --- | --- |
| Agent ID or Foundry Agent ID APIs change or are gated by preview permissions. | Keep Phase 1 runnable with standard Entra app certificate credentials; document the Agent ID-specific API calls separately. |
| Microsoft recommends managed identity federation for production Foundry agent blueprints. | Position certificate flow as an AgentCertBoss-specific high-assurance pattern and as a bridge for non-Azure or regulated scenarios. |
| Graph `addKey` requires proof of possession of an existing key. | For first certificate use app/blueprint update of `keyCredentials`; use `addKey` for subsequent rotations once an existing valid key is present. |
| Private key handling becomes the weak point. | Generate key outside the agent, store in Key Vault or secure local store for demo, and show private key never appears in Foundry prompts or code. |
| Pattern confusion: token-based cert flow and direct mTLS flow can be conflated. | Keep both flows in one diagram and script, and explicitly announce which path each demo call uses. |
| mTLS revocation appears delayed because of cache/OCSP timing. | Use short cache windows in the demo and show the configured status refresh policy before running revocation test. |

## Documentation links

### Microsoft Foundry and Entra Agent ID

- Foundry Agent Service overview: https://learn.microsoft.com/en-us/azure/foundry/agents/overview
- Foundry agent identity concepts: https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/agent-identity
- Foundry MCP server authentication: https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/mcp-authentication
- Foundry MCP tool connections: https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/tools/model-context-protocol
- Foundry prompt agent quickstart: https://learn.microsoft.com/en-us/azure/foundry/agents/quickstarts/prompt-agent
- Foundry hosted agent quickstart: https://learn.microsoft.com/en-us/azure/foundry/agents/quickstarts/quickstart-hosted-agent
- What is Microsoft Entra Agent ID: https://learn.microsoft.com/en-us/entra/agent-id/what-is-microsoft-entra-agent-id
- What are agent identities: https://learn.microsoft.com/en-us/entra/agent-id/what-are-agent-identities
- Agent identity blueprints: https://learn.microsoft.com/en-us/entra/agent-id/agent-blueprint
- Create an agent identity blueprint: https://learn.microsoft.com/en-us/entra/agent-id/create-blueprint
- Create agent identities: https://learn.microsoft.com/en-us/entra/agent-id/create-delete-agent-identities
- Agent autonomous app OAuth flow: https://learn.microsoft.com/en-us/entra/agent-id/agent-autonomous-app-oauth-flow
- Agent OAuth protocols: https://learn.microsoft.com/en-us/entra/agent-id/agent-oauth-protocols
- Agent tokens: https://learn.microsoft.com/en-us/entra/agent-id/agent-tokens
- Microsoft Graph agentIdentity resource: https://learn.microsoft.com/en-us/graph/api/resources/agentidentity?view=graph-rest-1.0
- Microsoft Graph agentIdentityBlueprint resource: https://learn.microsoft.com/en-us/graph/api/resources/agentidentityblueprint?view=graph-rest-1.0
- Graph create agentIdentity: https://learn.microsoft.com/en-us/graph/api/agentidentity-post?view=graph-rest-1.0
- Graph agentIdentityBlueprint addKey: https://learn.microsoft.com/en-us/graph/api/agentidentityblueprint-addkey?view=graph-rest-1.0

### Certificate authentication and Graph credential registration

- Microsoft identity platform certificate credentials: https://learn.microsoft.com/en-us/entra/identity-platform/certificate-credentials
- Create a self-signed certificate for app authentication: https://learn.microsoft.com/en-us/entra/identity-platform/howto-create-self-signed-certificate
- OAuth 2.0 client credentials flow: https://learn.microsoft.com/en-us/entra/identity-platform/v2-oauth2-client-creds-grant-flow
- Configure an app to expose a web API: https://learn.microsoft.com/en-us/entra/identity-platform/quickstart-configure-app-expose-web-apis
- Add a certificate to an app or service principal with Microsoft Graph: https://learn.microsoft.com/en-us/graph/applications-how-to-add-certificate
- Microsoft Graph keyCredential resource: https://learn.microsoft.com/en-us/graph/api/resources/keycredential?view=graph-rest-1.0
- MSAL Python client credentials with certificates: https://learn.microsoft.com/en-us/entra/msal/python/advanced/client-credentials
- MSAL .NET client credential flows: https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/web-apps-apis/client-credential-flows
- Managed identities overview: https://learn.microsoft.com/en-us/entra/identity/managed-identities-azure-resources/overview
- Configure an application to trust a managed identity: https://learn.microsoft.com/en-us/entra/workload-id/workload-identity-federation-config-app-trust-managed-identity

### Certificate standards and protocol references

- X.509 PKI certificate and CRL profile (RFC 5280): https://datatracker.ietf.org/doc/html/rfc5280
- Online Certificate Status Protocol, OCSP (RFC 6960): https://datatracker.ietf.org/doc/html/rfc6960
- Automated Certificate Management Environment, ACME (RFC 8555): https://datatracker.ietf.org/doc/html/rfc8555

## Suggested next build decision

Start from `mcaps-us/eps-demos-template`, then implement Option A and Option C together so the first demo already shows both certificate trust models. Keep Option E as a validation fallback if Agent ID permissions delay Pattern A. Once both lanes work with the mock service, swap the mock AgentCertBoss service for a production certificate manager API when access is available.

## Build submission decisions (locked v1)

1. **MVP scope:** Ship both Pattern A (Entra token) and Pattern B (direct mTLS) in the first build.
2. **Agent runtime:** Use a prompt agent first for simplicity. If Pattern B cannot be implemented cleanly in prompt-agent tooling, allow a hosted agent fallback for the mTLS lane only.
3. **mTLS trust boundary (simple default):** Terminate mTLS directly in the demo API service instead of introducing a gateway in v1, and use the same Entra-linked certificate as Pattern A.
4. **Tenant and permission dependency:** Start in FDPO first. If Graph writes for blueprint certificate credentials or app-role assignment are blocked by missing privileges, switch to a tenant/subscription where tenant admin rights are available.
5. **Certificate policy defaults (simple):** RSA-2048, EKU `clientAuth`, validity 30 days, renewal overlap 24 hours, SAN includes `URI:agentid://<agent-name>`.
6. **Revocation semantics for demo:** Pattern A enforces revocation by removing/disable cert in Graph and forcing fresh token acquisition each call. Pattern B enforces revocation by certificate status check on each request (or cache TTL <= 60 seconds).
7. **Authorization mapping:** Pattern A requires valid `aud` + `iss` + `roles` (`Maintenance.Execute`) and expected app/agent identity claims. Pattern B maps certificate thumbprint (plus optional SAN check) to allowed identity policy and verifies it matches the agent blueprint-linked certificate record.
8. **API contract (freeze for v1):**
   - `GET /maintenance/actions?assetId=` -> Pattern A bearer token
   - `GET /maintenance/actions-mtls?assetId=` -> Pattern B mTLS
   - Shared error model: `401` unauthenticated, `403` unauthorized, JSON error body with `code`, `message`, and `correlationId`.
9. **Acceptance evidence:** Record successful and failed calls for each pattern, rotation success, Graph update event, revocation enforcement event, and agent-level response proof.
10. **Security defaults:** Keep private keys out of repo, use encrypted local PFX for demo runtime, passphrase from environment variable, and redact cert/key material from logs.
11. **Public branding:** Keep public mock naming vendor-neutral (`AgentCertBoss`) across code, docs, diagrams, and sample identifiers.
12. **Repository source and destination:** Start from `mcaps-us/eps-demos-template`, preserve and use its included skills/scaffolding for implementation, and publish the resulting demo under `github.com/michaelsrichter` with public visibility.
13. **Delivery plan:** Build in three short phases: (a) template bootstrap + mock service + dual-auth API, (b) prompt-agent integration, (c) rotation/revocation evidence and demo polish.
14. **Headless execution requirement:** The required build and demo path must be fully scriptable and CI-friendly using API/CLI/IaC flows; browser or portal steps are optional troubleshooting only and not part of the success criteria.
