# Deployment

Deployment means publishing the app and setting up the Azure resources it uses.
These steps are for an authorized operator, not a website visitor.

**Terms used below:** A command-line interface (CLI) runs commands. Microsoft
Entra manages identities in a tenant, or organization directory. Microsoft
Graph manages its records. An application programming interface (API) handles
software requests. A certificate authority (CA) signs certificates. A Personal
Information Exchange (PFX) file bundles a certificate and private key.
Transport Layer Security (TLS) protects a connection; mutual TLS (mTLS) checks
certificates on both sides. A managed identity is an Azure-managed identity
used by the server.

The current authorized target is **Richter Cloud 150Credit** in the separate
personal Entra tenant. The website is
[AgentCertBoss](https://app-certboss-personal-xdpj7n.azurewebsites.net).
Share the password separately from the URL; visitors need no Microsoft account.
The estimated USD 25-35/month light-use cost is below the USD 50 target, not a
guaranteed billing cap. [Cost assumptions and controls](../cost/README.md).

## Repeat an existing personal deployment

From the project directory, with Azure CLI signed into the correct tenant:

```powershell
az account set --subscription fd38bfe4-1b60-405d-bff9-020f3ff54d88
.\tools\deploy-web.ps1 -ValidateOnly
.\tools\deploy-web.ps1 -EnableDemo
.\tools\smoke-hosted.ps1
```

Defaults select `certboss-personal`, Central US, B1 and a USD 40 resource-group
budget. The script checks the exact subscription/tenant pair, B1 and the
personal budget ceiling. The two previously authorized corporate subscriptions
remain explicit alternatives, not defaults. State files are subscription-scoped
and ignored. Never copy corporate password handoffs, CA keys or Foundry PFX files.

## Fresh dedicated Foundry provisioning

Provision hosting first with `-SkipPublish -EnableDemo`, then deploy the
dedicated personal account/model template and project:

```powershell
az deployment group create --subscription fd38bfe4-1b60-405d-bff9-020f3ff54d88 `
  --resource-group rg-certboss-personal-web --name certboss-personal-foundry `
  --template-file .\infra\foundry\personal-account.bicep
.\tools\provision-foundry.ps1 -ModelDeployment gpt-4.1-mini
.\tools\deploy-web.ps1 -EnableDemo
.\tools\foundry-operator.ps1 -Action Bootstrap
```

The account is `certboss-personal-foundry`, East US 2; its project is `certboss`.
The model is GPT-4.1 mini, version `2025-04-14`, Global Standard capacity 5.
Inference means running the model. This is pay-per-use, not reserved model capacity.
GPT-4o mini rejected fresh deployment as deprecating during migration.

The helper creates or reads the saved real prompt-agent version and specialized
Agent ID/blueprint, then assigns only the dedicated `Maintenance.Execute` API
role to the child. The App Service managed identity gets project-scoped Foundry
invocation access and authorized vault access. Graph credential management is
a separate explicit permission setup, not an automatic side effect of deployment.

Do not repeat Azure Resource Manager (ARM) project updates on a healthy project.
ARM manages Azure resources. The service that handles agent requests can take
several minutes to reflect a successful ARM update. Retries have a fixed limit.
Never delete a shared corporate Foundry account to repair this isolated demo.

## Password handoff

```powershell
.\tools\copy-demo-password.ps1
```

On the deploying Windows account this copies the Windows Data Protection API
(DPAPI)-protected password to
the clipboard without printing it. Paste, then clear the clipboard. Do not
commit or share ignored `.state\*.password.xml`. Another authorized operator
must retrieve `shared-demo-password` through an approved private vault connection.

## Infrastructure and startup

One Linux B1 worker hosts the user interface (UI), API and loopback TLS listener.
Loopback means the connection stays inside the server. Public website
access uses the app's shared-password session, not EasyAuth, App Service's built-in
sign-in feature. Key Vault remains private-only with virtual network (VNet)
integration and Private Link, a private Azure service connection. Private Domain
Name System (DNS) resolves its address. Both password
references must report `Resolved` before publication.

Secret initialization uses authorized ARM operations only after an exact
not-found result. Generic failures never authorize replacement. The CA password
must not be changed independently of the encrypted CA and Foundry key stores.
Do not log ARM secret request bodies or enable request tracing during setup.

Publication checks the real login form and anonymous API denial, not just ZIP
upload success. Slow platform certificate initialization required a bounded
600-second container startup allowance during migration. An initial default
platform page or transient 404 is not a successful app deployment.

On this single-worker Linux app, ZIP deployment initially left the old process
running against replaced assembly files. The deployed DLL hash matched the new
build while the old status response persisted; a later request logged
`BadImageFormatException`. A clean stop/start was required. After a code update,
verify the expected runtime status and actual route, not only the deployment
receipt. Plan a short maintenance window for in-place binary updates.

## Explicit Graph credential-management permission

The personal deployment uses the existing hosting managed identity, client ID
`678b14b8-9dc0-4446-88ad-0c679291c638`, to acquire its Graph bearer token.
The credential-only application permission is
`AgentIdentityBlueprint.AddRemoveCreds.All`. This permission has **tenant-wide
directory scope**, not an object-level restriction. The API client fixes the
target blueprint in server configuration. Before each credential collection
update it requires fresh certificate-backed child-token acquisition from a
registered active authorization certificate. That runtime restriction is not
a directory security boundary: Graph authorizes the PATCH with the managed identity.

**Current state:** the grant is retained on the managed identity. Automatic
rotation, overlap, removal and old-key denial were verified using the documented
blueprint `keyCredentials` PATCH operation. The specialized key-action endpoint
still returned 401, so it is not the active write path.
[Full evidence and implementation choice](known-issues.md).

The helper is pinned to the personal subscription, tenant and managed identity,
resolves the enabled Graph role from its live catalog, preserves unrelated grants,
and reads back the result. It never grants `ReadWrite.All`, an administrator
directory role or credential-management permission to the child agent.

```powershell
.\tools\configure-graph-credentials.ps1          # Read only
.\tools\configure-graph-credentials.ps1 -Apply   # Explicit admin grant
.\tools\configure-graph-credentials.ps1 -Remove  # Exact-grant rollback
```

The operator can administer this separate personal tenant. Azure subscription
ownership alone would not authorize this directory permission. An initial
grant to the blueprint principal was accepted, but its self-key requests still
returned 403 after propagation; that ineffective grant was removed. Management
is now separated from the certificate-authenticated agent. This tenant has no
subscribed P1 service plan for custom directory roles, so the object-scoped
custom-role option was not treated as an available licensed solution. No plan
was purchased and no corporate permission or policy was changed.

Grant propagation and managed-identity token caches can delay effective access.
Check the live operation before claiming success. Revoking the grant may not
invalidate already issued management tokens immediately. This permission adds
no Azure hosting resource; the existing USD 25-35 light-use estimate is unchanged.

## Lifecycle and operator recovery

Initial certificate registration succeeded in the personal tenant. Automatic
Graph errors remain explicit. Bootstrap uses the authorized owner's helper;
later registration/removal uses management-identity authorization and a fresh
certificate-backed token precondition. A failed rotation retains the exact encrypted pending key.

```powershell
.\tools\foundry-operator.ps1 -Action Status
.\tools\foundry-operator.ps1 -Action GraphDiagnostics -CertificateId <verified-active-id>
.\tools\foundry-operator.ps1 -Action Verify -CertificateId <bootstrap-id>
.\tools\foundry-operator.ps1 -Action Call -CertificateId <bootstrap-id>
.\tools\foundry-operator.ps1 -Action Rotate -CertificateId <bootstrap-id>
# If Graph rejects rotation, fix the cause and retry the exact pending key:
.\tools\foundry-operator.ps1 -Action RetryRegister -CertificateId <replacement-id> `
  -SignerCertificateId <verified-active-id>
# Owner-assisted recovery remains available when automation is unavailable:
# .\tools\foundry-operator.ps1 -Action Register -CertificateId <replacement-id>
.\tools\foundry-operator.ps1 -Action Verify -CertificateId <replacement-id>
.\tools\foundry-operator.ps1 -Action Call -CertificateId <replacement-id>
.\tools\foundry-operator.ps1 -Action Retire -CertificateId <bootstrap-id>
# If Graph removal fails, local retirement has still taken effect:
.\tools\foundry-operator.ps1 -Action Remove -CertificateId <bootstrap-id>
.\tools\foundry-operator.ps1 -Action Call -CertificateId <bootstrap-id>
```

`Register` and `Remove` use the authorized blueprint owner's delegated Graph
access, verify real object types, preserve other public keys and read back
the expected collection. Run one operator reconciliation at a time; these
collection updates are not a distributed transaction. `Remove` requires the
exact locally retired credential and another verified runtime credential,
and refuses to remove the last Graph key.

External removal does not silently clear the runtime's `removal-pending`.
Retiring the same record again now uses a verified active replacement, checks
Graph directly, and can mark the record removed if the key is already absent.
The read-back proves reconciliation; fresh-token 401 and old mTLS 403 prove
denial. Already-issued tokens can outlive key removal.
Keep one verified credential active. The runtime has an eight-record demo
limit, so repeated failed rotations should be reconciled, not retried blindly.
`RetryRegister` does not generate another key. It requires a different verified,
active signer and an active pending credential. Retirement requires another
verified active credential **before** local revocation and obtains a fresh
certificate-backed child token with that replacement, not the retiring key.

The PATCH update reads all public keys and refuses an incomplete or unclear
list. It preserves other certificates. If Graph supplies an ETag, a value that
marks the record version, the client uses `If-Match` to check that version.
It then confirms key IDs and public bytes. It can read back up to eight times,
three seconds apart, while identity servers catch up. It never blindly repeats
a write. Without an ETag, another controller could change the list during an
update. Run one controller and do not edit keys in the portal at the same time.
There is no background job for expiring certificates. "Automatic" means the
requested change completes without a separate operator Graph write.

## Scope and cleanup

All personal Azure services are in `rg-certboss-personal-web`, including
Foundry, for clear budget attribution. Stopping only the website does not stop
plan/private-endpoint charges. Remove only owned demo resources when ending
the demo. The corporate shared `mrichter-agents` account and its model in
resource group `ai` are not owned by this personal deployment.
