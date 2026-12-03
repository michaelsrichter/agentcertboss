# Authentication

## Website access

The hosted demo is publicly reachable over HTTPS but requires one shared
password. Visitors need no Microsoft Entra or Azure account. Set
`CERT_ACCESS_MODE=shared-password`; `CERT_SHARED_PASSWORD` must resolve to at
least 24 characters. The deployment generates a random 32-byte password and
stores it in private-only Key Vault. Managed identity reads it over Private
Link. Unresolved or short passwords stop startup.

`/login` and its stylesheet/icon are public. All application views, reference
documents, health, certificate-management and scripted-runtime APIs require
a session. Login and logout use antiforgery tokens. Password checks compare
fixed-size hashes in constant time. The cookie is encrypted/authenticated,
Secure, HttpOnly and SameSite=Strict. Sessions expire after eight hours;
changing the password and restarting invalidates existing sessions. The
password is not put in URLs, browser storage, source or logs.

Ten login submissions per minute are allowed across the host. This deliberately
does not trust spoofable forwarded-IP headers. Certificate routes retain their
API limit. Browser mutations reject cross-origin requests. Only one worker is
supported, and all password holders have the same demo permissions.

For local development, `CERT_ACCESS_MODE=local` is the default. Management
routes have no user login and listen only on loopback; do not expose that mode
to the internet. Shared-password remote binding requires App Service. EasyAuth
is disabled for visitors; Azure administrative deployment still uses the
operator's authorized identity in the selected subscription and tenant.

## Agent identity patterns

**Pattern A uses an access token.** The API validates signature, issuer,
audience, expiry, `Maintenance.Execute` role and configured agent identity.
Set `ENTRA_TENANT_ID`, `ENTRA_API_AUDIENCE`, `ENTRA_ALLOWED_AGENT_ID` and, if
needed, `ENTRA_AGENT_ID_CLAIM`. This separate agent-token pattern is not
website visitor sign-in. It returns HTTP 503 until configured. On the public
HTTP listener a successfully authenticated workload token can reach only
`/maintenance/actions` without a website session. Other management routes
still require the shared-password cookie even if an Authorization header is
present.

**Pattern B uses mutual TLS.** The loopback HTTPS listener requires a client
certificate signed by the demo authority. The API checks active inventory
status, certificate thumbprint and identity mapping on every request. The
scripted runtime may use only private keys it owns; matching metadata alone
does not join that allowlist.

`/maintenance/actions-mtls` may skip the browser session only on the distinct
loopback TLS port. The same route over public HTTP cannot bypass login,
even with forged localhost or Entra identity headers. App Service terminates
public HTTPS; the demo's real mTLS handshake occurs inside the host.

## Real Foundry certificate association

The Foundry prompt agent has a genuine, distinct Entra Agent ID and parent
blueprint. The operator helper checks Graph object types and their parent
relationship, registers only the public certificate and reads its bytes back.
The private key remains in an encrypted runtime PFX. The runtime's
registration check must obtain a fresh child Agent ID token and have the
maintenance API accept it before marking a credential `verified`.

The fresh personal deployment passed initial registration, live child-token
API authorization and same-certificate mTLS. The earlier FDPO issuer rejection
is historical. Local metadata and a proposed Graph key ID are still not proof;
an unverified credential cannot join the Foundry mTLS allowlist.

The app uses its managed identity to invoke Foundry. Separately, its tool
attempts certificate-signed blueprint authentication with `fmi_path`, then
exchanges T1 for a child T2 token scoped to the maintenance API.

Automatic Graph rotation/removal uses the hosting managed identity's bearer
and the documented credential-only blueprint PATCH operation. Its explicit
`AgentIdentityBlueprint.AddRemoveCreds.All` grant remains on that managed
identity only. It is tenant-wide, not scoped to this blueprint; neither the
blueprint principal nor child has this grant. Before writing, the runtime
requires fresh certificate-backed child-token acquisition with another verified
active credential and confirms its public key is registered. Graph does not
require a proof JWT for this PATCH: the extra certificate check is a runtime
precondition, not a directory boundary.

The complete public-key collection is preserved and read back. `If-Match` is
used only when Graph returns an ETag; without one, concurrent owner/controller
writes are not safe. The single-worker gate does not provide distributed
coordination. A stolen managed-identity token could manage credentials on other
blueprints despite the fixed target in this application.

Automatic overlap and removal were verified without broader permissions.
See [the evidence](../operations/known-issues.md). Retirement fails closed
locally and reports Graph failures explicitly. Already-issued
tokens may remain valid until expiry; Graph changes also have propagation
delay. See the [code tour](../code-tour.md).
