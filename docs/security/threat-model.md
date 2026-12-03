# Trust boundaries and threats

A **trust boundary** is where one service must check another service's proof.
The two projects have different jobs and different credentials.

| Threat | Control and remaining limit |
|---|---|
| CA receives a consumer private key | Enrollment accepts a signed public CSR only. The agent generates its key inside the hosted process. |
| Model changes the target, key or asset | The approved C# tool closure fixes these values. Only one tool execution is allowed per check. |
| Fake certificate label grants access | Entra checks signed assertions and API roles. mTLS checks chain, dates, active inventory and an exact verified public mapping. |
| Child token changes certificate mappings | Mapping writes require the separate hosted runtime identity and `AgentRuntime.Manage`, not `Maintenance.Execute`. |
| Public HTTP header spoofs a TLS certificate | Only the target's App Service forwarding boundary is supported. Kestrel is not directly public. Verify a forged-header denial during live release checks. |
| Read-only PKI client changes certificates | `Certificates.Read` permits only GET issuer/inventory/record routes; mutation needs Manage and an allowed caller. |
| Credential enters telemetry | Fixed safe logger inputs; no general HTTP/body/model logging, no exporter disk retry storage; synthetic marker checks against stored traces. |
| Concurrent rotation loses keys | Preserve and read back the whole public collection; one controller/shared session. No distributed compare-and-swap is claimed without a Graph ETag. |
| Hosted platform credential is misrepresented | The platform identity is separate from the assigned user-owned certificate workload blueprint/child. Hidden platform credentials are not replaced. |
| Stolen Graph runtime token | Credential-only permission is still tenant-wide. The application's fixed blueprint is not a directory boundary. |
| Agent vault public network access | Entra exact-secret RBAC and encryption apply. Private networking remains a tracked production gap. |
| Shared password abuse | Host-only sessions, antiforgery checks, request limits and a monthly model allowance. Every password holder still shares administrative demo state. |
| Certificate expires before a meeting | Current dates and explicit verification are visible. No unattended renewal job exists. |

This is not a production certificate service. It has no connected EJBCA,
hardware-backed client key, live OCSP/CRL service or immutable audit store.
See [authentication](auth.md), [key custody](secrets.md), and
[known issues](../operations/known-issues.md).
