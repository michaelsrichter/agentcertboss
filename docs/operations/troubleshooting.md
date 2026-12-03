# Troubleshooting

Start with the exact returned stage, status and trace ID. Do not turn on raw
request, token, certificate or model-content logging.

| Symptom | Check |
|---|---|
| Cannot sign in | Use the correct portal and shared password. Cookies are not shared across hosts. Reload the form after an antiforgery error. |
| Generic PKI machine 401 | Token issuer, audience and expiry. V2 audience is the bare API client-ID GUID; request `api://GUID/.default`. |
| Generic PKI machine 403 | Exact caller object ID and `Certificates.Manage` or read-only `Certificates.Read`. A read token cannot mutate. |
| Hosted endpoint 500 | Read that Foundry session's logs. An active version does not prove a valid runtime configuration. |
| Missing telemetry destination | Use `CERTAGENT_MONITOR_CONNECTION_STRING`; Foundry can override the reserved Application Insights variable. |
| Agent key storage 403 | Check the actual hosted instance principal's exact-secret role and the agent vault network path. |
| Entra token 401 | Check current certificate dates, assigned user-owned blueprint public key, child linkage and propagation. |
| Token API 403 | The token must contain the exact configured child `oid` and `Maintenance.Execute`. |
| mTLS no HTTP response | The network/TLS handshake failed. This is not an API status or success. |
| mTLS API 403 | Check CA chain, client-auth usage, current public inventory and exact verified mapping at the target. |
| Registration uncertain | Reconcile the same pending key; preserve the complete Graph key collection. Do not issue replacements blindly. |
| Monitor table empty | Allow ingestion delay, then verify export identity, destination and fixed query. Local prepared events are not storage proof. |
| Monitor link opens a sign-in/error | Azure sign-in and workspace read access are separate from the demo password. Check the returned trace/span query, not a generic dashboard. |
| Old code after ZIP | Stop/deploy/start. A running .NET worker must not read replaced assemblies. Verify the source stamp. |
| azd cannot access personal subscription | Azure CLI and azd may use different accounts. Use an isolated, supported CLI-auth configuration or sign into the intended account manually. |
| NuGet restore fails TLS | The checked-in `NuGet.config` uses Microsoft's public mirror. Do not suppress version-downgrade errors. |

For hosted logs, use `azd ai agent show`, then `azd ai agent monitor` with the
actual session ID. Do not paste access tokens or environment secrets into an
issue, screenshot or public repository.
