# Known issues and access limits

**Quick terms:** Foundry runs the AI model and its agent instructions. Entra
keeps the agent's identity records. A blueprint is the parent identity record
that holds the public certificate. Microsoft Graph is the API used to update
that record. A managed identity is the Azure host's own identity.
The private key stays on the server; it is not the public certificate.
An HTTP 200 result means a request passed. An HTTP 401 or 403 means access
was blocked. Mutual TLS checks certificates on both sides of a connection.

## Current personal deployment and verified evidence

The user authorized the move to **Richter Cloud 150Credit** in a separate
personal Entra tenant, with fresh credentials and a USD 25-35/month light-use
estimate. The site is
[AgentCertBoss](https://app-certboss-personal-xdpj7n.azurewebsites.net).
All demo Azure resources, including the dedicated Foundry account, are in
`rg-certboss-personal-web`. No corporate policy was changed.

Cutover cleanup is confirmed: the old owned corporate `rg-certboss-web`
was deleted and `az group exists` returned `false`. The shared corporate
`mrichter-agents` account in resource group `ai` remains `Succeeded` and was
not deleted. Its old project and directory objects are retained as historical
configuration, not a second running website.

| Live evidence, 29 October 2026 | Result |
|---|---|
| Foundry resource / project | `certboss-personal-foundry` / `certboss`, East US 2 |
| Model / agent | GPT-4.1 mini / `agentcertboss-maintenance-agent:1` |
| Specialized child Agent ID | `9155d9f7-1d04-456b-a92d-9be9e7664872` |
| Specialized parent blueprint | `03e793c6-eae3-40a5-b09b-43874bdc065c` |
| Public certificate registration | Graph read-back matched public bytes and credential ID |
| Actual certificate-backed token/API call | HTTP 200; exact child and `Maintenance.Execute` role accepted |
| Same certificate over real loopback mTLS | HTTP 200 |
| Replacement registration and verification | Automatic credential-only Graph PATCH; both authentication paths returned 200 |
| Old-key removal | Automatic PATCH/read-back confirmed absence and preserved every remaining public key |
| Fresh token with removed old key | Entra HTTP 401, `invalid_client` / `700027`; maintenance API not called |
| Old certificate over real mTLS | HTTP 403, inactive certificate |

### Resolved: automatic Graph credential management

**Verified end to end on 29 October 2026.** The hosting managed identity holds
the documented credential-only `AgentIdentityBlueprint.AddRemoveCreds.All`
application permission. The runtime now uses Microsoft's supported blueprint
**PATCH `keyCredentials`** operation instead of the failing key-action route.
This is an explicit implementation choice, not a silent fallback or a broader
permission grant.

Before each write, the runtime obtains a fresh certificate-backed child token
with a verified active authorization certificate. Graph itself authorizes the
PATCH using the managed identity, not a certificate proof JWT. The runtime
reads the full public-key collection, checks the real blueprint and signer,
preserves unrelated keys, uses `If-Match` when Graph returns an ETag, and
confirms all expected key IDs and exact public bytes. Read-back alone is
retried, at most eight times with three-second intervals; the write is not
silently repeated.

| Live automatic lifecycle evidence | Result |
|---|---|
| Fresh rotation | `cert_dfb7317e24c347f38003d357c3cfcc07`, Graph key `b1eb7801-e343-4470-93c5-2a9738857009`; registered and verified without owner credential writes |
| New certificate SHA-256 | `F39648D0E58378BDBEB597AE49FA3DAA6203FDA40354E97846ECBC4189C48822` |
| Old credential during overlap | `cert_5bcd6f88598c4640a82da98bb57d5644`; token API 200 and mTLS 200; response `resp_0329380d472f85cc006ae3db75ca048194bd7e5b3ee595da54` |
| Replacement during overlap | Token API 200 and mTLS 200; response `resp_023849338a72ab50006ae3db7c4f70819585b5292237b1f826` |
| Automatic old-key retirement/removal | Runtime state `removed`; Graph key `e86835bc-a4e6-4dc0-9e43-069d3b840907` absent |
| Preserved keys | `393a4479-b69f-4d89-8f87-396d138a0387`, `4eee789c-2947-4bb6-83ba-8a644617e97a`, `935b2931-5265-4dd6-9cae-8155a1ec0645`, and the new replacement |
| Removed credential, fresh call | Token endpoint 401; maintenance token API not called; mTLS 403; response `resp_00966612344fb37a006ae3db99624c8197be7838bf7fb6a315` |
| Historical external removal | A fresh replacement-authorized Graph read confirmed absence and reconciled the original `removal-pending` record to `removed` |

This permission has **tenant-wide credential-management scope**, not an
object-level restriction. The API's fixed blueprint target and certificate
precondition are runtime controls, not directory-enforced scoping. The grant
is retained only on the hosting managed identity; the blueprint and child did
not receive credential-management permission. No `ReadWrite.All`, directory
administrator role, new service or paid license was added.
[Explicit setup and rollback](deploy.md).

### Historical key-action failure and the supported alternative

| Authorization investigation, 29 October 2026 | Actual result |
|---|---|
| Current operator's personal directory authority | Global Administrator; separate from Azure subscription ownership |
| Blueprint-principal grant of `AgentIdentityBlueprint.AddRemoveCreds.All` | Assignment accepted and read back; fresh self-key requests still returned 403 `Authorization_RequestDenied`; ineffective grant removed |
| Hosting managed identity with the same credential-only permission | Assignment accepted and read back; no `ReadWrite.All` or administrator role granted |
| Managed-identity bearer diagnostics | Decoded audience matched Graph and `roles` included the exact required permission; token contents were not exposed or treated as validated authorization |
| Specialized `addKey` with that bearer and existing-certificate proof | HTTP 401 `Authentication_MissingOrMalformed`: `Access Token missing or malformed` |
| API versions exercised | The specialized beta and v1.0 action routes both rejected the request |
| Proof lifetime | Corrected to exactly `nbf + 10 minutes`, following the published contract |
| Object-scoped custom directory role option | No subscribed P1 service plan was found; no license was purchased or unlicensed custom role configured |
| Read-only bearer probes | Both managed-identity and blueprint bearer requests returned Graph 200 without any certificate proof being sent |
| Final directory state | Credential-only grant retained on hosting managed identity for the verified PATCH path; ineffective blueprint grant removed; child permissions unchanged |
| Post-rollback Foundry/tool run | `resp_029aa4031db4c136006ae3d3ac905481979e7bd2ecbf1d142e`: fresh token API 200 and same-certificate mTLS 200 |

The exact cause of the specialized action's 401 remains unexplained, but it no
longer blocks the solution: the documented PATCH alternative uses the same
minimum permission and passed the full lifecycle above. No broader grant was
needed. See Microsoft's [property-specific permission contract](https://learn.microsoft.com/graph/api/agentidentityblueprint-update?view=graph-rest-1.0).

The first successful PATCH briefly read back a stale pre-write collection.
It correctly returned an error rather than claiming success. A later owner
read confirmed the exact new public key, and a fresh token verified it. The
final implementation handles this propagation with bounded read-only polling.
Both previously pending diagnostic credentials were subsequently registered;
one has now been automatically retired and removed.

`RetryRegister` reuses an exact pending key with a different verified active
authorization certificate, without consuming another manifest slot. Retirement
requires another verified active credential before local revocation. The
owner's helpers remain explicit bootstrap/disaster-recovery tools, not part of
the verified automatic rotation/removal sequence.

This is a **single-worker demonstration**. When Graph supplies no ETag, the
collection update is not a distributed compare-and-swap transaction. Do not
run out-of-band owner writes or another controller concurrently. A production
system needs stronger coordination and conflict recovery. No background
expiry scheduler or automatic manifest archival is deployed.

### Deployment issues resolved during migration

New GPT-4o mini deployment failed with `ServiceModelDeprecating`; the fresh
deployment uses supported GPT-4.1 mini instead. Initial low TPM quota was
increased to capacity 5 for the two-request tool loop; this is pay-per-token,
not provisioned throughput. Cold start ran the platform default app before
publication and exceeded an approximately 50-second probe during certificate
store initialization. A bounded 600-second startup allowance and restart
allowed the real login form and certificate runtime to become ready. Initial
publication readiness failure was not mistaken for successful deployment.

In-place ZIP binary replacement also left a running worker reading changed
assembly files (`BadImageFormatException`). The uploaded DLL hash matched the
build while the old status route persisted. A clean stop/deploy/start avoided
that mismatch. Future in-place deployment uses a short maintenance window and
verifies actual runtime readiness, not just the ZIP receipt.

Azure's automatically generated failure-anomaly alert deployment initially
failed because `Microsoft.AlertsManagement` was unregistered in the personal
subscription. Registering that provider and retrying the exact exported
monitoring template succeeded. No unrelated resource was adopted.

Directory propagation can be uneven immediately after adding a key: one
verification returned 200 while the next fresh exchange returned 401.
A repeat approximately 25 seconds later returned token API 200 and mTLS 200.
The transient denial was displayed, not converted into a success. Avoid
blind repeated paid calls while waiting for registration propagation.

### Request-log read-back query

The 3 December release check found a query error, not a missing identity
permission. Azure had stored the request logs, but the website's read-back
query returned HTTP 502 because Azure rejected its unquoted `time` column
name with HTTP 400. The fixed query quotes that name when selecting and
sorting records. Running the exact corrected query against the real workspace
returned the eight approved columns, including allowed and denied checks.
No broader permission or new Azure resource was needed.

## Historical FDPO blocker: corporate policy rejects the demonstration issuer

**Observed 2026-10-22.** The real Foundry prompt agent, distinct Entra Agent
ID, parent blueprint and maintenance API role assignment exist. The operator
owns the blueprint and can manage its credentials. The app also generated
a real CSR, CA-issued certificate and encrypted runtime PFX.

Registering that public certificate on the blueprint failed with:

| Evidence | Observed result |
|---|---|
| Microsoft Graph operation | `PATCH /beta/applications/{blueprintId}` with public `keyCredentials` only |
| Error code | `CredentialUntrustedIssuerAsPerAppPolicy` |
| Detail | `UntrustedIssuer`: certificate not issued by a trusted authority under the assigned policy |
| Policy ID in Graph's response | `9d2624cb-b59a-459a-bb1a-31e4ec43bf74` |
| Graph read-back | Blueprint `keyCredentials` remains empty |
| Runtime state | `pending-registration`; the Graph key ID is proposed, not registered |
| What is not proven | Successful live certificate-backed Agent ID token acquisition, Graph self-key rotation or removal |

This is a **trusted-issuer policy restriction**, not a missing Azure
subscription role or a model quota issue. The individual
`/policies/appManagementPolicies/{id}` lookup returned HTTP 404 because this
is the **tenant default policy**. A subsequent read of
`/beta/policies/defaultAppManagementPolicy` returned the same policy ID and
confirmed that it is enabled:

| Default-policy restriction | Read-only discovery result |
|---|---|
| `trustedCertificateAuthority` | Enabled, referencing 15 certificate-based application configurations |
| `asymmetricKeyLifetime` | Enabled, maximum `P367D` |
| Approved authority configuration read | `/beta/directory/certificateAuthorities/certificateBasedApplicationConfigurations` returned **403 Authorization_RequestDenied** |

The operator can read the default policy, but cannot read its referenced CA
configurations. Consequently the approved issuer names, certificate chains
and enrollment mechanisms are still unknown. No broader permissions or
policy exceptions were requested or granted.

No corporate identity policy was weakened, disabled or bypassed. We did not
replace the Agent ID with an ordinary app registration or claim that native
managed-identity federation proves the requested certificate flow.

### Compliant next steps

1. Have the FDPO identity administrator resolve the certificate-based
   application configuration IDs referenced by the tenant default policy,
   identify an approved issuing authority and provide its permitted enrollment
   mechanism and required chain/credential policy. Reading that authority
   configuration is currently forbidden to this operator.
2. Configure a real approved issuer, for example a permitted Keyfactor
   enrollment connector. Keep key generation in the runtime and submit only
   its CSR. Adapt chain validation and certificate storage to that issuer.
3. Register and read back the public certificate on the **same real
   blueprint**, then obtain a fresh child Agent ID token for the maintenance
   API and verify its signature, role and identity there.
4. Verify both auth paths using the same certificate, rotation overlap,
   Graph removal, mTLS denial and fresh-token denial after propagation.

Any tenant-level policy change requires the organization's authorized process.
Do not simply trust this demonstration CA across the corporate tenant.

## Historical corporate verification

The deployed version **2** was invoked on 2026-10-22. It requested the
approved maintenance function, received the real tool results and returned
a final model answer. Its identity and blueprint are specialized Entra
objects, not fabricated names.

The token endpoint actually returned **401**, `invalid_client` /
`700027`; the maintenance JWT API was **not called**. The real loopback mTLS
API returned **403** because registration is unverified. The UI reports those
distinct stages. This verifies the live model/tool/result round trip and
fail-closed denial, not successful certificate authentication.

The separate scripted **Agent demo** demonstrates real mTLS allow, overlap,
retirement and denial. Its synthetic credentials are deliberately not
presented as Entra registrations. The Foundry view displays the policy
blocker and denies unverified certificate access rather than silently
falling back to the scripted identity.

## Historical corporate hosting and current visitor access

The previous app ran in **MCAPS-mrichter**, corporate FDPO, East US 2:
[open AgentCertBoss](https://app-certboss-f2znuy.azurewebsites.net).
The first personal deployment was removed during that earlier corporate
move. The new personal deployment above is fresh and separately authorized.

Visitors use a shared password, not an Entra account. The local password
handoff is Windows-DPAPI-encrypted; use `tools/copy-demo-password.ps1`, paste
into the form and clear the clipboard. Everyone with that password can change
demo state. There are no per-person roles or audit identities.

Corporate policy also disables public Key Vault access. The app complies
through VNet integration, Private Link and private DNS. Both password
references resolve. Private networking costs extra. Budget alerts are not spending caps. The
new personal resource-group budget includes its dedicated Foundry account;
the old corporate budget excluded its shared account.

New Foundry projects, and control-plane project updates, temporarily returned
`ResourceNotFound: The project does not exist` from the agent data plane even
after ARM reported success. Bounded readiness retries resolved that propagation
delay; do not recreate the project or change tenant policy in response.
App Service rollout also temporarily returned login HTTP 500 before settling;
ZIP publication alone is not proof that the application is ready.

## Hosting and storage limitations

- Only one worker is supported. Inventory and credential manifests are JSON
  files, not a distributed transactional store.
- Real mTLS happens on loopback inside the host. External-agent mTLS through
  public App Service ingress remains future work.
- Scripted private keys are memory-only and are lost on restart. Foundry PFX,
  CA, inventory and session keys persist under `/home/data/certboss`.
- The Foundry runtime allows eight persisted demonstration credentials;
  there is no automatic archival or unattended renewal scheduler.
- PFX is encrypted, but it is not HSM-backed. The CA password also encrypts
  the Foundry PFX files; rotate it only with a coordinated key-store migration.
- Graph retirement failure stops local mTLS and records pending removal.
  It must be reconciled; already-issued tokens can remain valid until expiry.
- A global login rate limit can temporarily block all visitors during abuse.
  Model requests incur real charges, including failed-auth demonstration runs.

## Source publication

The current source `LICENSE` is MIT. Earlier internal-only template notes are
historical, not the current license. The explicitly authorized personal public
repository is [michaelsrichter/agentcertboss](https://github.com/michaelsrichter/agentcertboss).
It begins with a reviewed source snapshot, not private template/deployment
history. Workplace meeting evidence, passwords, private keys, local deployment
state and generated artifacts are not published. The website retains its
shared-password visitor boundary.

## 3 December 2026: expired-credential recovery

**Why the old demo stopped working:** the certificates had expired.
The app still showed an old `verified` flag. That flag meant a check had
passed in the past, not that the certificate could still work today.
The app also had no scheduled renewal and no way to recover when every
previous certificate was inactive.

Read-only inspection found every previously verified Foundry client certificate
had expired on 28-29 November UTC. The persisted `verified` registration flag
was historical evidence, not proof of present certificate validity. The
website now excludes expired certificates when choosing a default credential
or an automatic lifecycle signer. Old records remain selectable for denial
demonstrations and audit.

The earlier bootstrap-only enrollment guard prevented recovery when no signer
remained active. Recovery enrollment is now allowed only when **every** prior
runtime certificate is inactive. It returns a pending credential; it never
writes Graph, verifies itself or weakens expiry checks. The operator must
register its exact public key and run fresh verification. The eight-record
runtime quota remains in force. There is still no unattended renewal scheduler.

An expired certificate may fail the TLS handshake before an HTTP request reaches
the API. That result is shown as **no HTTP response**, not HTTP 200 or an invented
403. Flow A and Flow B evidence remain separate.

The recovery path was exercised in the personal tenant on 3 December:
certificate `cert_86091aa9c0f740fb90c7f42378340cd6`, public Graph key
`3650e4e3-0aef-4e3a-996a-45f2ad9ad4a3`, SHA-256
`F088C997504D189D1D7C9978D98B082A4204770E0A5718C8A14CD85605B373B5`.
Graph confirmed the parent/child relationship and exact public key. Fresh
verification returned token API 200. A real Foundry model/function/result
round trip then returned **Flow A 200 and Flow B 200** with the same fingerprint.
The expired prior certificate returned **Entra 401 / 700027** and a failed
mTLS handshake, correctly labeled **no HTTP response**. An independent scripted
hosted lifecycle check also proved mTLS 200 during rotation overlap and 403
after retirement. The remaining eighth Foundry manifest slot is reserved for
a presenter-initiated rotation; these checks did not consume it.

The expired-certificate test reproduces a real failure with the old material,
and the replacement passes both flows. This strongly explains a failed demo
after the expiry dates. There are no historical request traces proving the
cause of every earlier button click, so this is not a claim of exact
request-by-request certainty. It is not the old corporate CA-policy blocker.

### Before a live demo

Check the expiry dates, run **Verify** on the intended credential, then run
both flows in the agent workspace. Both results must show HTTP 200.
An old `verified` label or a healthy login page is not enough.
If there is no active certificate, use the guarded recovery helper, register
the exact new public key, and verify again. Do not weaken the expiry check.

There is still **no scheduled pre-expiry renewal**. The UI now avoids expired
defaults and signers, and the recovery path is available if every old record
is inactive. An operator must still renew before expiry. The new
[request logs](/monitor) show current run evidence, not reconstructed past logs.
