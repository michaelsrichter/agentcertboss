# Operate the demo

| Task | Guide |
|---|---|
| Run a web demonstration | [Web demo scenes](web-demo.md) |
| Deploy to the authorized personal Azure subscription | [Deployment](deploy.md) |
| Understand evidence and earlier tenant/region problems | [Azure readiness](azure-readiness.md) |
| Review evidence and lifecycle permission gaps | [Known issues](known-issues.md) |
| Revert application code safely | [Rollback](rollback.md) |
| Diagnose common failures | [Troubleshooting](troubleshooting.md) |
| Check stored request logs without exposing credentials | [Safe request logs](../telemetry/events.md) and [cloud proof view](/monitor) |

Use the subscription/tenant-guarded PowerShell deployment script and Bicep, not the
inherited template's `azd up`. Shared-password visitor access must remain
enabled. The generated HTML library is part of each application publication.

## Automation status

The repository contains GitHub workflow guardrails and publishes a reviewed
snapshot to the personal public `michaelsrichter/agentcertboss` repository. No
live GitHub-to-Azure deployment pipeline is configured. Deployment has been performed
using the authorized operator's selected-tenant Azure identity. Automated unattended
certificate renewal is not enabled.

On 2 November 2026, source was moved to `C:\src\agentcertboss` and pushed to
GitHub. The inherited CI conditions were corrected. GitHub accepted the workflow,
but each job stopped before execution: **GitHub Actions hosted runners are
disabled for this repository** by enterprise policy. Local build, tests, lint
and secret scans passed. That failure applied to the old corporate-account repository; it is not evidence
about the personal public repository. No enterprise policy was changed and no
self-hosted runner was configured.

The personal repository can run hosted CI. Its first run passed backend,
frontend, Bicep and guidance checks. The secret job used the action's older
default scanner, which did not recognize the scoped allowlist format.
Pinning Gitleaks 8.30.1 matches the local scanner. The existing exceptions are
limited to public role IDs, a method signature and an intentionally invalid
JWT fixture; they do not permit real secrets.

The corrected personal hosted CI run passed all five jobs: backend, frontend,
Bicep, guidance and secret scanning. The public checkout fixes line endings
to LF so Windows source extraction and `.NET format` agree with Linux CI.

Initial certificate registration is an explicit operator action and succeeded
in the personal tenant. Later registration/removal is automatic through the
documented credential-only PATCH API. The hosting managed identity holds the
explicit `AgentIdentityBlueprint.AddRemoveCreds.All` permission, which is
tenant-wide, not blueprint-scoped; the child has no credential-management grant.
Overlap, removal and fresh-token/mTLS denial were verified. Do not make concurrent
portal/operator credential edits. FDPO policy is unchanged.

## Request-log setup and checks

The app sends small, approved request records to the existing personal
Application Insights resource and Log Analytics workspace. These are separate
from the local certificate event list. The [logging guide](../telemetry/events.md)
shows every field and the fixed cloud query.

`infra/web-demo/monitor-access.bicep` can add only the two scoped monitoring
roles without redeploying the app or vault. The main template uses the same
module. The hosting identity gets Monitoring Metrics Publisher on this
Application Insights resource and Log Analytics Reader on this workspace.
The read role covers the whole dedicated workspace; the safe output is
enforced by application code.

Set `CERT_MONITOR_ENABLED=1`, `CERT_MONITOR_WORKSPACE_ID` and the existing
`APPLICATIONINSIGHTS_CONNECTION_STRING`. The app uses managed identity in
Azure. Turn off local-key ingestion on Application Insights. Remove the App
Service auto-instrumentation extension and disable broad HTTP, console and
authentication diagnostic exports, as the main template does. Keep resource
audit logs and platform metrics. Model-content capture flags stay false.
CI's `FAKE_AI=1` disables environment-based cloud export.

For each release, run both flows, then find the returned trace ID in actual
cloud rows. Send a made-up credential marker in a header and check that it
does not appear in the stored trace. A local queue entry, setup flag or
successful request alone is not proof of cloud delivery. Keep 30-day retention
and the 0.05 GB daily target cap. There is still no scheduled certificate
renewal; check expiry and freshly verify before presenting.
