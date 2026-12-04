# Known issues and release evidence

The current design has two independent code projects: a generic certificate
service and a real .NET hosted agent. A **certificate authority (CA)** signs
public certificates. **Foundry** hosts the agent code and model calls.
**Entra** manages identities and permissions.

## Current limits

| Limit | Meaning and operator action |
|---|---|
| No unattended renewal | Certificates last up to 30 days. Verify and run both flows before presenting. Rotate before expiry. |
| Demonstration CA | No live EJBCA service, hardware security module, OCSP or CRL service is connected. |
| Separate workload identity | Foundry's platform blueprint remains platform-managed. The demo assigns a user-owned certificate blueprint and child Agent ID for the two API flows. |
| Agent vault public network endpoint | Entra exact-secret authorization still applies. Private connectivity from the hosted sandbox is an explicit remaining gap. |
| Shared password and shared state | Every password holder can change this demonstration's credentials. |
| One controller | The protected state is not a distributed transaction. Do not run competing sessions or portal/owner Graph writes. |
| Graph permission scope | `AgentIdentityBlueprint.AddRemoveCreds.All` is tenant-wide. A fixed target in code is not directory-enforced scoping. |
| Ingestion delay | A trace ID or portal link alone does not prove Azure Monitor has stored a row. Open the query and find the actual result. |
| Budget is an alert | Low use is planned below USD 50; a budget alert is not a hard spending cap. |

## Refactor deployment findings, 3 December 2026

The initial .NET hosted version was created and became active in the existing
personal Foundry project. Its first model-free status call failed because
Foundry overwrote the reserved `APPLICATIONINSIGHTS_CONNECTION_STRING` at
runtime. The saved definition was correct; the process saw an empty value.
The app now uses its own `CERTAGENT_MONITOR_CONNECTION_STRING` setting and
checks the logger before reporting readiness. The corrected hosted version
returned real status with `practiceModel=false`.

The machine-wide azd 1.25.5 could not use the installed agents extension.
A task-local 1.40.1 resolved that conflict. A second issue was account routing:
azd held a corporate sign-in while Azure CLI was signed into the personal
tenant. An isolated azd configuration delegated to the already authenticated
personal CLI without changing global sign-in.

During release, the shared Azure CLI default later changed back to a corporate
subscription. Explicit `--subscription` still protected resource commands, but
azd's delegated authentication used the CLI default user. A task-local
`AZURE_CONFIG_DIR` selected the cached personal account without changing the
shared profile. The release script now rejects a mismatched default before a
hosted deploy. Private authentication caches are never committed.

The first portal status call returned 403 even with the correct consumer role.
It was reusing an operator-created Foundry session. Sessions are caller-bound.
The gateway now creates and saves its own session under its managed identity,
separately for each deployed version. The corrected portal returned real hosted
status without a broader permission grant.

The full new journey then passed: hosted enrollment, exact public-key
registration, fresh verification, remote token API 200 and network mTLS 200.
Rotation verified a replacement before retirement; the retired key returned
fresh-token 401 and mTLS 403. A forged public certificate header without a
TLS private key was rejected with 401.

Actual Azure Monitor link queries each found one matching flow span. The
complete browser-run trace contained three approved request rows plus a
standard SDK tool span. All four were checked: the synthetic credential marker
and untrusted caller trace each had zero matches. This does not claim that all
Azure records have only the website's eight fields.

After those checks, the generic CA's nine obsolete agent-runtime files were
removed following a Windows-protected backup and exact file hash/version
checks. Its old Graph, Foundry and Monitor permissions were removed. The CA's
own key, vault access and public inventory were preserved.

The existing template's budget parameter file also interfered with hosted
packaging. Hosted deployment now has its own existing-project infrastructure
path. Existing-source initialization populated the required project binding;
its default Responses protocol and shortened environment block were replaced
with the intended Invocations manifest. No duplicate Foundry account or model
was created.

The available Microsoft package mirror lacked the newest Invocations preview
and some matching preview dependencies. A coherent, compiled set uses Agent
Framework Foundry 1.24.0-preview.261006.1, Invocations 1.0.0-beta.7, and Azure
Monitor exporter 1.7.0. `NuGet.config` records the public Microsoft mirror.
Tests do not hide downgrade errors or suppress credential failures.

## Why the earlier live demonstration failed

All four previously verified certificates had expired on 28–29 November,
before the 2 December meeting. The old `verified` flag remembered historical
success; it did not prove that a certificate was still valid. There was no
renewal scheduler, and bootstrap-only enrollment blocked all-expired recovery.

A replacement was registered and verified in the earlier monolithic version.
Both flows then returned 200. The expired key reproduced Entra 401/700027 and
a failed TLS connection with **no HTTP response**. This strongly explains
the failure, but historical per-click traces were unavailable. It does not
prove that every click during that meeting had the same cause.

The refactor keeps validity checks and explicit recovery. It also makes
registration, verification and the two separate observed results visible.
New request traces help diagnose future failures without collecting credentials.

## Historical issues, not current architecture

The former FDPO tenant rejected the demonstration CA with
`CredentialUntrustedIssuerAsPerAppPolicy`. Moving this owned demo into the
authorized personal tenant avoided that policy without weakening it.

Specialized Graph `addKey`/`removeKey` requests failed despite the documented
credential permission. The supported blueprint `keyCredentials` PATCH worked,
preserving unrelated public keys with bounded read-back verification.

In-place replacement of running .NET binaries once caused
`BadImageFormatException`. Release scripts now stop/deploy/start and check
the real application, not only an upload receipt. Cold starts can still take
several minutes.

A synchronous stopped-site ZIP request also returned HTTP 504 even though
Kudu later confirmed the exact deployment completed successfully. The server
copy took over five minutes, beyond the front-end request window. The release
script now uses asynchronous upload, skips unnecessary Kudu warmup, and polls
the exact returned deployment ID before starting the site. An uncertain
upload is never blindly repeated.

The old request-log read-back query used an unquoted `time` name. Azure had
stored the rows but rejected that query with 400; the website returned 502.
The corrected fixed query quotes the column. It did not need broader access.
