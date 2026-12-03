# Troubleshooting

Find the symptom in the left column, then follow the check on the right.
Do not repeat a failed credential update until you know which keys Graph holds.

**Terms used in the table:** An application programming interface (API) handles
software requests. A certificate authority (CA) signs certificates. A Personal
Information Exchange (PFX) file holds a certificate and private key. Pattern A
uses an Entra access token; Pattern B uses mutual Transport Layer Security
(mTLS), which checks certificates on both sides of a secure connection.
Microsoft Graph manages directory records. Azure Resource Manager (ARM)
creates Azure resources. A managed identity is an Azure-managed identity
used by the server. UTC means Coordinated Universal Time.

**Reading errors:** An audience is the API a token is meant for. A fingerprint
or thumbprint identifies one certificate. Propagation means a change takes time
to reach all service copies. Reconciliation means reading the actual keys and
repairing a pending change. Bounded retries stop after a fixed limit.

| Problem | Check |
|---|---|
| API does not start | Set `CERT_CA_PASSWORD` in the shell and confirm that ports 8088 and 8443 are free. |
| Certificate files are missing | Check the user's local application data folder or the configured `CERT_DATA_DIR`. |
| PFX creation fails | Set `AGENT_CERT_PFX_PASSWORD` and confirm that `CERT_STATE_DIR` points outside the repository. |
| Pattern A returns 503 | Set the Entra tenant, API audience, and allowed agent ID. |
| Pattern B returns 503 | Set the allowed agent ID, blueprint ID, and certificate thumbprint. |
| Pattern B returns 403 | Check the client certificate's chain, expiry, inventory status, and all three configured identity values. |
| Source publication status | The MIT source is public at `michaelsrichter/agentcertboss`. Private state and earlier private history are not published. |
| Graph says `CredentialUntrustedIssuerAsPerAppPolicy` | The demo CA is not approved by corporate issuer policy. Stop and use the compliant recovery plan in known issues; do not weaken policy. |
| Foundry says the project does not exist just after ARM creation/update | Wait for data-plane propagation with bounded readiness retries. Do not recreate the project or adopt another agent by name. |
| Foundry call returns 403 | Verify the website managed identity has Foundry User access on the dedicated project. This is separate from the child's maintenance API role. |
| Foundry runtime reports pending registration | A proposed key ID is not a Graph credential. Check public certificate read-back and actual token/API verification. |
| Live token acquisition fails | Verify issuer trust, Graph credential, certificate dates, blueprint/child relationship, correct `fmi_path`, API audience and narrow role assignment. |
| New key appears after a failed rotation | It may be persisted as pending. Reconcile the exact certificate/key ID before retrying; do not overwrite other Graph keys. |
| Retirement returns a Graph error | Local mTLS is stopped but Graph removal is pending. Reconcile removal; do not describe the operation as fully successful. |
| Automatic Graph key write returns 403 | Check the hosting identity's exact credential-only grant and audience using the read-only diagnostics. The active implementation uses documented blueprint PATCH, not the historically rejected key actions. Retry the exact pending key after resolving authorization; do not broaden permissions blindly. |
| Graph write succeeds but read-back conflicts | Allow bounded read-only convergence, check actual public-key state before retrying, and stop concurrent owner/controller mutations. Do not repeat an uncertain write blindly. |
| Foundry monthly allowance is exhausted | HTTP 429 `foundry_monthly_limit` counts paid attempts including failures; UTC month rollover resets it. Do not delete the usage file to evade the cost control. |
| App Service returns 500 during rollout | Check container startup and application logs, wait for actual readiness and test login again. ZIP upload success is not runtime readiness. |
| Old `verified` certificate fails both flows | Check `notAfter`. Verification is past evidence, not a new expiry check. If all records are inactive, follow the guarded recovery steps in known issues. |
| No HTTP status for mutual TLS | The certificate handshake may have failed before an HTTP request was sent. Do not read this as HTTP 200 or an API-level 403. |
| No cloud request rows | Check logging is enabled, the managed identity's scoped publisher/reader roles, workspace cap, and service health. Wait a few minutes. Local events do not prove cloud delivery. |
| nuget.org restore fails with TLS `HandshakeFailure` | This machine's direct connection failed. Restore the same public package from Microsoft's public `dotnet-public` feed. Do not disable TLS checks. Exporter 1.4.0 is compatible with the existing Azure.Identity dependency; exporter 1.10.0 requires a separate identity-library migration. |
