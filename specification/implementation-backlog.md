# Implementation backlog

## Milestone 0 - Repository bootstrap and public setup

- [ ] Create demo repository in `github.com/michaelsrichter` using `https://github.com/mcaps-us/eps-demos-template` as the source template.
- [ ] Keep template structure and included skills/scaffolding as the baseline implementation path.
- [ ] Confirm repository visibility is public.
- [ ] Add a basic public-repo safety check: no secrets, private tenant IDs, or internal-only endpoints in committed files.
- [ ] Add headless bootstrap scripts for repo setup and environment initialization (no required browser steps).
- [ ] Add Bicep and az CLI orchestration for provisioning/configuration tasks in the demo path.

## Milestone 1 - Mock AgentCertBoss certificate manager

- [ ] Implement mock AgentCertBoss API from `mock-agentcertboss-openapi.yaml`.
- [ ] Create local development CA on first startup.
- [ ] Store cert inventory and events in SQLite or JSON.
- [ ] Support CSR enrollment.
- [ ] Support renewal.
- [ ] Support revoke/retire.
- [ ] Add a simple inventory page or CLI output for demo visibility.

## Milestone 2 - Entra protected API

- [ ] Register protected API app in Entra.
- [ ] Expose application role `Maintenance.Execute`.
- [ ] Script Entra app and role setup via az CLI and/or Graph APIs.
- [ ] Build Pattern A token-auth endpoint with JWT validation.
- [ ] Add allowed-agent / role checks for Pattern A.
- [ ] Build Pattern B mTLS endpoint with client certificate requirement.
- [ ] Add certificate identity mapping policy for Pattern B (thumbprint or SAN mapping).
- [ ] Enforce that Pattern B accepts only the certificate thumbprint linked to the agent identity blueprint registration.
- [ ] Add certificate status check integration for Pattern B (CRL/OCSP or AgentCertBoss-backed status cache).
- [ ] Create sample maintenance response payload.
- [ ] Add negative test for missing/invalid token on Pattern A.
- [ ] Add negative test for revoked/invalid cert on Pattern B.

## Milestone 3 - Agent certificate automation

- [ ] Generate key pair and CSR locally.
- [ ] Call mock AgentCertBoss enrollment endpoint.
- [ ] Convert returned certificate to Graph `keyCredential` shape.
- [ ] Register public certificate on the agent identity blueprint.
- [ ] Persist proof that the same thumbprint is used for Pattern A Graph registration and Pattern B mTLS calls.
- [ ] Persist local state: cert ID, thumbprint, Graph key ID, expiry.
- [ ] Store private key in Key Vault/HSM-backed storage for the production-like path, or encrypted local PFX outside the repo for the local path.
- [ ] Implement token acquisition using the private key to sign the blueprint client assertion.
- [ ] Implement direct mTLS call path using the same issued certificate.
- [ ] Implement rotation with overlap.
- [ ] Implement cleanup: remove Graph credential and revoke/retire cert.
- [ ] Demonstrate that AgentCertBoss revocation triggers Graph credential removal and blocks new token acquisition.
- [ ] Demonstrate that revoked cert blocks direct mTLS calls based on status check policy.

## Milestone 4 - Foundry agent integration

- [ ] Create Foundry prompt agent as default runtime.
- [ ] Publish agent and capture distinct identity metadata.
- [ ] Configure Pattern A MCP or A2A tool connection with `agentic-identity` token auth.
- [ ] Configure Pattern B tool path that calls mTLS endpoint via runtime auth component.
- [ ] If prompt-agent tooling cannot support Pattern B cleanly, add hosted-agent fallback for Pattern B only.
- [ ] Assign API app role to the published agent identity.
- [ ] Validate agent can call protected API via Pattern A and Pattern B.
- [ ] Validate rotation does not break either runtime path.
- [ ] Validate revocation behavior differs as expected across Pattern A and Pattern B.

## Milestone 5 - Demo polish

- [ ] Add dashboard/log view showing issued/renewed/revoked certificates.
- [ ] Add diagram export from `architecture-sequence.mmd`.
- [ ] Add one-command setup where possible.
- [ ] Record known limitations and preview dependencies.
- [ ] Document FDPO-first execution and explicit fallback to an admin-controlled tenant if Graph permissions are blocked.
- [ ] Document how the implementation uses the template repository's included skills/scaffolding.
- [ ] Document headless-only execution path (API/Bicep/az/gh) as the primary demo run mode.
- [ ] Prepare integration discussion questions:
  - Which external certificate manager API should the integration target first: REST enrollment, ACME, or another connector?
  - Should the manager retain private keys or should the customer generate keys/CSRs and keep private keys in Key Vault/HSM?
  - How should agent identity metadata, sponsors, and owners be modeled?
  - What renewal/approval policy is recommended for autonomous agents?
  - How should revocation map to Entra credential removal and agent deactivation?
