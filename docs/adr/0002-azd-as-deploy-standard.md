# ADR 0002: Azure Developer CLI (azd) as the deploy standard

This architecture decision record (ADR) describes the template's original
deployment plan. A command-line interface (CLI) runs commands. Azure Developer
CLI (`azd`) sets up resources and publishes code. Continuous integration and
delivery (CI/CD) checks and publishes changes automatically. OpenID Connect
(OIDC) lets that process prove identity without storing a client password.
Idempotent means repeating a command reaches the same intended state.
The current app's deployment steps are in [Deployment](../operations/deploy.md).

- Status: accepted
- Date: 2026-08-05
- Context: `eps-demo-devx` requires a single command that brings up the whole
  environment from scratch, and the uniform CLI's `deploy` verb needs one
  real implementation shared by every demo. Architects are already expected
  to have the Azure CLI installed and signed in.
- Decision: `make deploy` runs `azd up`. `infra/main.bicep` and
  `infra/main.bicepparam` follow azd's conventions (subscription-scoped
  entrypoint, `AZURE_ENV_NAME`/`AZURE_LOCATION` read via
  `readEnvironmentVariable`). An `infra/hooks/preprovision.*` script derives
  `AZURE_PRINCIPAL_ID` and `AZURE_BUDGET_EMAIL` automatically so architects
  never hand-export them.
- Consequences:
  - Good: one command (`azd up`) provisions infra and (once `azure.yaml`
    lists services) deploys code — idempotent, re-runnable.
  - Good: CI/CD can reuse the identical flow with `azd auth login`
    (federated/OIDC, no client secret) — see `.github/workflows/deploy.yml`.
  - Bad: adds `azd` to the prerequisite list alongside `az`; mitigated by
    including it in `.devcontainer/devcontainer.json`.
