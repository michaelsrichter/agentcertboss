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

## Recorded verification, 3 December 2026

| Actual check | Observed result |
|---|---|
| Independent generic CA | Service and device CSRs accepted and retired without any agent identity field |
| Hosted runtime | `certificate-agent:3`, .NET Agent Framework, `practiceModel=false` |
| Hosted certificate acquisition | Key generated in Foundry, public CSR signed by the separate CA, protected state saved in the agent vault |
| Assigned user-owned blueprint | Exact public certificate registered and fresh child token accepted |
| Flow A | Remote token API returned 200 |
| Flow B | Separate network mTLS API returned 200 |
| Each actual Monitor link | Its decoded query returned exactly one matching stored flow span |
| Rotation and retirement | Replacement verified first; retired key returned token 401 and mTLS 403 |
| Forged public certificate header | No TLS private key supplied; target returned 401 |
| Complete browser-run trace | Four spans: three approved request rows plus one standard SDK tool step; fake credential and caller-trace markers had zero matches |
| Issuer custody cleanup | Nine obsolete runtime key/manifest files removed only after protected backup and exact hash/version checks |
| Issuer privilege cleanup | Old Graph credential grant, Foundry role and Monitor roles removed; issuer vault access preserved |
| Browser views | Separate live portals, both flow links, desktop/320px light/dark screenshots, no script errors or page overflow |

These are dated observations, not a promise that a certificate stays valid.
The footer and returned runtime version identify the current release.

Before sharing, require both actual flow results, a deliberate denial, actual
Monitor rows, working flow-specific Azure links, and phone/dark-mode screenshots.
Record remaining limits in [known issues](known-issues.md).
