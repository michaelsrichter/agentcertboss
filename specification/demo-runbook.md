# Demo runbook

## 5-minute talk track

1. **Set the problem.** "AI agents are non-human identities. At enterprise scale, they need the same credential lifecycle governance as servers, workloads, and devices."
2. **Create the agent.** Show the Foundry agent and the published identity metadata: `agentIdentityId` and `agentIdentityBlueprintId`.
3. **Issue the certificate.** Run the certificate automation command. It calls the mock AgentCertBoss API with a CSR and receives a short-lived client authentication certificate.
4. **Register by API.** Show the automation adding the public certificate to the agent identity blueprint through Microsoft Graph. No portal upload.
5. **Call Pattern A (cert to Entra token).** Ask the agent to perform the protected maintenance lookup through token auth. The API accepts the call because the agent identity receives an Entra token backed by the certificate credential.
6. **Call Pattern B (direct mTLS).** Ask the agent to perform the same lookup through the mTLS endpoint. The API accepts the call because client cert validation and cert status checks pass.
7. **Rotate and revoke.** Trigger rotation and then revoke old cert. Show Pattern A blocking new tokens only after Graph credential removal, and Pattern B blocking revoked mTLS cert by status check policy.
8. **Close.** "This is the pattern AgentCertBoss can own: agent certificate policy, issuance, inventory, renewal, revocation, and audit across token and mTLS trust models."

## Build defaults for v1

- Build both auth lanes in v1: Pattern A (Entra token) and Pattern B (direct mTLS).
- Use one shared certificate lifecycle for both lanes: Pattern B must use the same certificate that is registered on the agent identity blueprint for Pattern A.
- Use a Foundry prompt agent by default to keep the demo simple.
- If direct mTLS cannot be cleanly wired through prompt-agent tooling, keep Pattern A in prompt agent and move only Pattern B to a hosted-agent or helper runtime path.
- Terminate mTLS in the demo API service for v1 rather than adding a gateway layer.
- Start implementation from `https://github.com/mcaps-us/eps-demos-template` and use the template's included skills/scaffolding.
- Publish the resulting demo repository under `github.com/michaelsrichter` with public visibility.
- Keep the build and demo headless: use API calls, Bicep, az CLI, GitHub CLI, and scripts. Do not require browser or portal UX steps in the success path.

## Build steps

### 0. Bootstrap repository from template

- Create a new public repository under `github.com/michaelsrichter` using `https://github.com/mcaps-us/eps-demos-template` as the source template.
- Keep the template structure and included skills as the baseline implementation path.
- Confirm no tenant secrets or private environment details are committed, since the destination repo is public.
- Implement all setup steps as scripts or CLI commands so the bootstrap can run non-interactively.

### 1. Confirm access prerequisites

- Start in the FDPO tenant first.
- A tenant admin or app owner is still required to pre-grant Graph permissions and app-role assignment rights used by automation:
  - update blueprint/application certificate credentials
  - assign API app roles to the published agent identity
- If these permissions are not available in FDPO, switch to a tenant/subscription where admin rights are available.

### 2. Prepare Microsoft Entra objects

- Register or create the protected demo API app registration.
- Expose an application role such as `Maintenance.Execute`.
- Configure the API audience, for example `api://agentcertboss-agent-demo-api`.
- Prepare a Graph-enabled automation principal with permission to update application credentials for the agent identity blueprint.
- Perform these setup steps via az CLI and Microsoft Graph APIs (no required portal path).

### 3. Create and publish the Foundry agent

- Create `agentcertboss-maintenance-agent` in a Foundry project.
- Add a tool instruction such as: "Before answering maintenance authorization questions, call the maintenance API tool."
- Publish the agent to get a distinct identity.
- Use API/CLI-based automation for create/publish where supported by the template workflow.
- Record:
  - Foundry project endpoint
  - agent application endpoint
  - `agentIdentityId`
  - `agentIdentityBlueprintId`
  - blueprint application object ID

### 4. Stand up the mock AgentCertBoss service

Implement `mock-agentcertboss-openapi.yaml` using FastAPI, Express, .NET, or another lightweight framework.

Minimum behavior:

- Generate or load a mock issuing CA.
- Accept CSR enrollment requests.
- Issue short-lived certs, for example 15 or 30 days.
- Store inventory in SQLite or a JSON file for demo simplicity.
- Emit lifecycle events.
- Support renewal and revocation.

### 5. Build certificate automation

Implement a CLI/script with commands like:

```powershell
.\agent-cert.ps1 bootstrap `
  -AgentName agentcertboss-maintenance-agent `
  -AgentIdentityId <agentIdentityId> `
  -BlueprintObjectId <blueprintObjectId> `
  -AgentCertBossBaseUrl http://localhost:8088
```

Responsibilities:

- Generate key pair and CSR.
- Call mock AgentCertBoss `POST /v1/certificates/enroll/csr`.
- Convert certificate to DER/base64 for Graph.
- Register public certificate on the agent identity blueprint.
- Reuse that same certificate for the direct mTLS endpoint path.
- Store private key/PFX securely for the runtime/auth component. For the PoC, use an encrypted PFX outside the repo; for the production-like path, use Azure Key Vault or HSM-backed storage. Do not upload the private key to Entra or put it in the Foundry agent definition.
- Write certificate ID/thumbprint to a local state file.

### 6. Build protected API / MCP endpoints for both auth modes

Minimum endpoints:

- `GET /maintenance/actions?assetId=P-103` (Pattern A token-auth endpoint)
- `GET /maintenance/actions-mtls?assetId=P-103` (Pattern B direct mTLS endpoint)

Pattern A requirements:

- Validate JWT:
  - issuer from tenant
  - audience equals the protected API App ID URI
  - app role or allowed `azp`/agent identity claim
- Return sample maintenance authorization data.

Pattern B requirements:

- Require client certificate at TLS handshake.
- Validate certificate chain and validity period.
- Enforce certificate status checks from CRL/OCSP or a fresh AgentCertBoss-backed status cache.
- Map certificate identity (for example thumbprint or SAN) to allowed agent policy.
- Verify the mTLS certificate thumbprint matches the certificate registered on the agent identity blueprint.

Pattern A trust note:

- The API trusts the Microsoft Entra token, not the certificate directly.
- The certificate proves the agent identity blueprint to Entra during token acquisition.
- Mock AgentCertBoss revocation should trigger Graph automation that removes the certificate credential from the blueprint, which blocks new Pattern A tokens after removal.

For a baseline Foundry-native token path, wrap this as a remote MCP server or A2A endpoint and configure Foundry connection auth:

```bash
azd ai connection create agentcertboss-maintenance-api \
  --kind remote-tool \
  --target https://<api-host>/mcp \
  --auth-type agentic-identity \
  --audience "api://agentcertboss-agent-demo-api"
```

For the AgentCertBoss certificate-backed Pattern A path, the tool should call the runtime auth component, which signs the blueprint client assertion with the private key, obtains the Entra access token, and then calls the token-auth endpoint.

For Pattern B, the tool should call the runtime auth component that presents the same AgentCertBoss-managed client certificate directly to the mTLS endpoint.

### 7. Demo certificate rotation

Rotation command:

```powershell
.\agent-cert.ps1 rotate `
  -CertificateId <currentCertId> `
  -BlueprintObjectId <blueprintObjectId> `
  -AgentCertBossBaseUrl http://localhost:8088
```

Expected steps:

- Generate a new key pair and CSR.
- Renew through mock AgentCertBoss.
- Register new public certificate on blueprint.
- Verify Pattern A token acquisition and token-auth API call.
- Verify Pattern B mTLS API call with the new cert.
- Remove old public certificate from Graph.
- Retire/revoke old certificate in mock AgentCertBoss.
- Confirm Pattern A blocks new token acquisition after Graph removal.
- Confirm Pattern B blocks old revoked cert by status check.

## Validation checklist

- Certificate enrollment request includes agent metadata.
- Certificate appears in mock AgentCertBoss inventory.
- Graph shows public certificate credential on blueprint.
- Pattern A token-auth endpoint denies calls from unassigned or unknown identity claims.
- Pattern A token-auth endpoint allows the agent identity after app role assignment.
- Pattern B mTLS endpoint allows active client certificates and denies revoked certificates.
- Rotation completes without service interruption because old and new certificates overlap.
- Private key is not written to repo or shown in logs.

## Demo data

Suggested sample user prompt:

> Check whether pump P-103 can be recalibrated today. If approved, summarize the authorization source and next maintenance step.

Suggested protected API response:

```json
{
  "assetId": "P-103",
  "authorized": true,
  "maintenanceWindow": "2026-10-14T14:00:00Z/2026-10-14T16:00:00Z",
  "requiredAction": "calibration_check",
  "policy": "Agent identity must hold Maintenance.Execute app role",
  "identityAssurance": "certificate-backed Entra Agent ID"
}
```

Suggested agent response:

> Pump P-103 is authorized for a calibration check in tomorrow's maintenance window. The authorization came from the protected maintenance API, which accepted the request from this agent's certificate-backed Microsoft Entra Agent ID. Next step: prepare the calibration checklist and create the work order for the approved window.
