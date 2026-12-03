# Personal Azure release checklist

The approved subscription is **Richter Cloud 150Credit**. All owned resources
are in `rg-certboss-personal-web`. The corporate issuer policy was not changed.
Old shared corporate resources are not part of this deployment.

| Resource | Purpose |
|---|---|
| `app-certboss-personal-xdpj7n` | Generic certificate service and green portal |
| `app-certagent-personal-xdpj7n` | Separate purple agent portal |
| `app-certagent-target-xdpj7n` | Remote token/mTLS maintenance target |
| `certboss-personal-foundry/certboss` | Existing Foundry account and project |
| `certificate-agent` | .NET code-hosted Agent Framework agent, Invocations 2.0 |
| `kv-certboss-p-xdpj7nhm` | Existing private issuer and shared-password vault |
| `kv-certagent-xdpj7n` | Separate agent-owned protected credential state |
| `appi-certboss-personal-xdpj7n` | Existing Application Insights destination |
| `log-certboss-personal-xdpj7n` | Existing 30-day log workspace |

The source build stamp, active Foundry version and actual returned flow rows
are release evidence. Configuration alone is not evidence that a flow worked.
The [deployment guide](deploy.md) gives the checks and scripts.

The initial hosted deployment became active; its first status call found a
reserved telemetry environment-variable override. The corrected version
returned real hosted status with `practiceModel=false`. Do not reuse the
former prompt-agent evidence as proof of the new remote mTLS path.

Before sharing, require both actual flow results, a deliberate denial, actual
Monitor rows, working flow-specific Azure links, and phone/dark-mode screenshots.
Record remaining limits in [known issues](known-issues.md).
