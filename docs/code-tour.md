# Code tour: from a private key to an agent's API call

This tour follows one request rather than listing every source file. The code
excerpts below are **extracted from the current source during the web build**.
The build fails if a named anchor disappears. No private keys, tokens, secret
values, or private configuration are published.

**Terms for this walkthrough:**

- An **application programming interface (API)** handles requests from software.
  A **software development kit (SDK)** is a library that helps call a service.
- **Public key infrastructure (PKI)** is the system used to issue and check
  certificates. A **certificate authority (CA)** signs them.
- A **runtime** is the server code that runs the tool. A **managed identity**
  is an Azure-managed identity used by that server.
- A **certificate signing request (CSR)** carries the public key for signing.
  A **Personal Information Exchange (PFX)** file holds a certificate and private key.
- **Transport Layer Security (TLS)** protects a connection. **Mutual TLS
  (mTLS)** checks certificates on both sides. **Loopback** keeps the connection
  inside the server. **HTTP** is the protocol used for the API requests.
- **Entra** manages identities in a tenant, or organization directory.
  **Graph** manages its records. A parent blueprint holds the public certificate;
  the child Agent ID names the agent asking for access.

## Start in the two workspaces

Open the **Agent Cert Boss** PKI console at `/` to see issuance, public
inventory and lifecycle events. It is an original mock administration screen,
not an installed EJBCA product. Open the visually separate **agent workspace**
at `/foundry` to follow key generation, CSR issuance, blueprint registration
and both workload flows with the same certificate fingerprint.

Use these sections as a guided walkthrough: steps 2-4 explain **how the agent
gets and associates its certificate**; steps 5-6 show **Flow A, certificate to
Entra tokens**; step 7 shows **Flow B, direct mTLS**. The private key remains
in the runtime in both flows. The browser and Foundry model only see safe
evidence. The [API/SDK inventory](api/authentication-stack.md) lists every
authentication interface and distinguishes the mock CA from future EJBCA work.

Each extracted code label links directly to the corresponding public GitHub
source lines. Clean release builds use the full source commit, not a moving
branch. This document and the excerpt are built together.

## Recorded live proof

The real Foundry prompt agent exists and has requested `check_maintenance`.
Microsoft Graph confirms a real `agentIdentity`, its parent
`agentIdentityBlueprint`, and registered public certificates in the separate
personal tenant. A fresh automatic rotation passed both child-token API and
same-certificate mTLS authentication during overlap. Automatic retirement then
removed only the old public key: its fresh token request returned 401 and mTLS
returned 403. The earlier FDPO issuer restriction remains historical; no
corporate policy was weakened. These are recorded checks, **not a promise that
an old 30-day certificate is still valid**. Check current validity and run
Verify before presenting. See [the recorded evidence](operations/known-issues.md).

On 3 December the all-expired recovery path restored a fresh registered
certificate. The live Foundry tool returned 200 for both flows; an expired
credential separately returned Entra 401 and an mTLS handshake failure.
That failure produced no HTTP API response. The preserved extra credential
slot allows a presenter to demonstrate the next rotation explicitly.

## 1. Foundry owns the agent definition, not the private key

The prompt agent's model and instructions come from `config/models.json` and
`config/maintenance-agent.txt`. Foundry runs the model and requests the
approved function. The app executes the function; the model does not receive
an assertion-signing key or gain permission by writing an answer.

`FoundryAgentClient.RunAsync` permits exactly one `check_maintenance` call and
requires its asset argument to match the user's synthetic asset. Extra calls,
unknown functions and changed arguments are rejected before execution.

```source-snippet
{"file":"backend/AgentCertBoss.Api/FoundryAgentClient.cs","anchor":"if (calls.Length != 1","lines":13}
```

The app's managed identity authenticates **calls to Foundry**. That identity
is not the agent's identity when the maintenance tool calls the API.

## 2. The server generates the key and CSR

`FoundryRuntime.IssueAsync` generates an RSA private key. A certificate signing
request (CSR) contains the public key and proves possession of the private
key. It includes both the policy-required agent-name URI and the actual
Entra Agent ID URI. The private key never enters the browser or prompt.

```source-snippet
{"file":"backend/AgentCertBoss.Api/FoundryRuntime.cs","anchor":"using var rsa = RSA.Create(2048);","lines":12}
```

The certificate service validates the signed request, subject, subject
alternative names and allowed policy. It signs a 30-day client certificate
with the local demonstration authority. It stores only the public certificate
and lifecycle data in inventory.

## 3. Inventory records the association, but does not prove it

The enrollment request records the **real** agent identity and parent
blueprint from deployment metadata:

```source-snippet
{"file":"backend/AgentCertBoss.Api/FoundryRuntime.cs","anchor":"AgentName = options.AgentName,","lines":5}
```

A caller can put an ID in metadata without owning that identity. Therefore
the maintenance API does not trust arbitrary metadata alone. For the Foundry
runtime, the credential must be runtime-owned, locally active and verified by
an actual certificate-backed token call accepted by the maintenance API.

## 4. Only the public certificate belongs on the blueprint

The private key is attached to the returned public certificate and exported
to an encrypted PFX under `/home/data/certboss/foundry`. The PFX password is
the Key Vault-resolved CA password. The manifest contains certificate IDs,
proposed Graph key IDs and registration state, not private keys.

The public registration payload is:

```source-snippet
{"file":"backend/AgentCertBoss.Api/AgentCertificateClient.cs","anchor":"public static object PublicKey(","lines":11}
```

`tools/foundry-operator.ps1 -Action Bootstrap` verifies the Graph object types
and parent relationship, then registers the public credential on the
**blueprint application**, not on the child agent principal. It reads the
credential back and compares the certificate bytes. It refuses to overwrite
other certificate credentials.

Once bootstrapped, automatic rotation uses `AgentCertificateClient.AddKeyAsync`
and the managed-identity Graph PATCH path described in step 8. The blueprint
is the credential parent; the child has a separate identity and explicit API
role. Neither private keys nor every resource permission are automatically
copied into a child agent.

```source-snippet
{"file":"backend/AgentCertBoss.Api/FoundryRuntime.cs","anchor":"using var withKey = publicCertificate.CopyWithPrivateKey(rsa);","lines":11}
```

**Verified in the fresh personal tenant:** Graph accepted the issued public
certificate, read-back matched its bytes and key ID, and a real certificate
token/API call returned 200. FDPO issuer rejection is historical evidence.
A generated `GraphKeyId` alone is still only a proposed identifier.

## 5. A signed assertion authenticates the blueprint

For Pattern A, the runtime signs a short-lived JSON Web Token (JWT) assertion
using the certificate's private key. This JWT is a signed message with claims,
or facts about the caller and intended use. The
assertion includes the blueprint as issuer and subject, the tenant token
endpoint as audience, a short expiry and a unique `jti` to identify it.
`X509SigningCredentials` adds the certificate thumbprint header.

```source-snippet
{"file":"backend/AgentCertBoss.Api/AgentCertificateClient.cs","anchor":"var jwt = new JwtSecurityToken(","lines":3}
```

The first token request uses the blueprint client ID and the child's
`fmi_path`, with the token-exchange scope. Entra must recognize the public
certificate on that blueprint or it rejects the request.

```source-snippet
{"file":"backend/AgentCertBoss.Api/AgentCertificateClient.cs","anchor":"private Task<string> BlueprintTokenAsync(","lines":16}
```

## 6. The second exchange obtains the child's API token

The blueprint token, often called T1, is an assertion for the child's
client-credentials request. The requested audience is our maintenance API,
not Graph or Foundry. The resulting T2 token identifies the **child agent**.

```source-snippet
{"file":"backend/AgentCertBoss.Api/AgentCertificateClient.cs","anchor":"var exchange = await BlueprintTokenAsync(","lines":12}
```

The runtime sends T2 to `/maintenance/actions`. The API independently
validates Entra's signature, tenant issuer, token audience, expiry,
`Maintenance.Execute` role and configured agent identity. A signed token
for the wrong API or wrong agent is rejected.

```source-snippet
{"file":"backend/AgentCertBoss.Api/Program.cs","anchor":"if (!MaintenanceAuthorization.HasRequiredIdentity(","lines":10}
```

This exact route can accept a validated workload token without the shared
website cookie. That exception does **not** open inventory, documentation,
Foundry management or any other route. Website access and workload
authentication remain separate.

## 7. The same certificate takes a different path over mTLS

For Pattern B, the runtime presents that same certificate on a real TLS
connection to the loopback listener. It verifies the server's name and
issuing authority; it does not disable server certificate validation.

```source-snippet
{"file":"backend/AgentCertBoss.Api/FoundryRuntime.cs","anchor":"private async Task<FoundryTransportResult> MtlsCallAsync(","lines":18}
```

Kestrel requires a client certificate. The handler checks the active public
inventory record and the runtime's verified agent/blueprint mapping. A copied
agent ID in a CSR cannot enter that allowlist. The external App Service TLS
edge is **not** an mTLS gateway; this handshake happens inside the host.

## 8. Rotation preserves overlap; retirement fails closed

Rotation generates a new private key and certificate. The hosting managed
identity acquires a Graph bearer with the explicitly granted credential-only
`AgentIdentityBlueprint.AddRemoveCreds.All` permission. This permission is
tenant-wide, not scoped to the fixed blueprint. The child has no Graph write
permission.

`AddKeyAsync` first obtains a fresh child token using an existing verified
authorization certificate. It then reads the specialized blueprint's complete
public-key collection, confirms that certificate is registered, and appends
only the new public credential. Graph authorizes the documented credential-only
**PATCH**, not a certificate proof JWT. The certificate precondition is enforced
by this runtime; it is not an extra directory-enforced restriction.

```source-snippet
{"file":"backend/AgentCertBoss.Api/AgentCertificateClient.cs","anchor":"private async Task WriteKeysAsync(","lines":23}
```

The client preserves other keys. When Graph returns an ETag, a value that marks
the record version, it sends `If-Match` to check that version before updating.
It then checks all expected key IDs and exact public bytes. Graph may briefly
return old data after a successful write. Only reads are retried, at most
eight times with three-second intervals. A mismatch stays a visible conflict;
the write is never blindly repeated. Without an ETag, the app's local lock
cannot protect against another controller. Do not edit credentials in the
portal while the controller is updating them.

The specialized `addKey` action returned 401 even with a bearer that passed
Graph GET. Its exact failure remains unexplained. The supported PATCH route
passed live using the **same** permission; no broader role or new license was
needed. [Investigation and evidence](operations/known-issues.md).

`Verify` proves actual child-token/API acceptance before the new credential can
authorize mTLS. The `RegisterAsync` route and `RetryRegister` helper can retry
an exact pending certificate using a different verified active authorization
certificate, without issuing another key or consuming another manifest slot.

Retirement first stops local certificate access and records `removal-pending`,
then removes that public key with the same PATCH/read-back flow, using an
already verified active replacement for fresh certificate authentication.
It refuses to retire the last verified active credential
before changing local state. A Graph failure returns an explicit error
and leaves retryable evidence; it is not reported as successful removal.

```source-snippet
{"file":"backend/AgentCertBoss.Api/FoundryRuntime.cs","anchor":"if (record.Status is not (\"retired\" or \"revoked\"))","lines":13}
```

Already-issued API tokens may remain valid until their expiry. Removing a
Graph credential stops **new** token requests after the identity servers
catch up; it does not erase existing bearer tokens. A bearer token is a signed
proof that a caller presents for access. mTLS checks local
inventory on each call, so local retirement denies it immediately.

This automatic cutover was verified in Azure: Graph read-back confirmed the
old key absent and all remaining keys preserved, then fresh-token 401 and
mTLS 403 proved denial. Retrying retirement can reconcile an already externally
removed key only after a new Graph read confirms absence. The owner's `Remove`
helper remains explicit recovery, not a required automatic lifecycle step.
There is no background expiry scheduler.

If every runtime certificate has expired or otherwise become inactive, the
normal active-certificate rotation path cannot recover itself.
`foundry-operator.ps1 -Action Recover` requests a new **pending** credential.
The server refuses recovery while any existing certificate is active.
The operator then runs `Register` and `Verify` for that exact ID. Recovery does
not bypass Entra validation, re-enable old certificates or pretend an expired
signer is usable. It remains within the eight-record demo limit.

## 9. The model sees safe tool results, not credentials

The returned tool evidence contains certificate ID, SHA-256 thumbprint,
proposed Graph key ID, agent/blueprint IDs, actual response status, and the
step that produced it. When Entra refuses a token, the maintenance API was
not called; the UI says so. It does not invent an API response.

Foundry receives the tool output and writes its final answer. That answer is
escaped as text, not inserted as executable HTML. Tool status is shown
separately, so a fluent answer cannot hide failed authentication.

## 10. Request logs show the result, not the credential

The agent run and each completed flow get a linked log record. A **trace ID**
is a random code that links these steps. The runtime starts it before the
model call. It records actual status codes and elapsed time, not the request
or response text. The final model reply must finish before the whole run can
be marked complete.

```source-snippet
{"file":"backend/AgentCertBoss.Api/FoundryRuntime.cs","anchor":"using var requestLog = telemetry?.Start();","lines":4}
```

The logger sends only this named source to Azure Monitor. It has no input
for a token, password, key, certificate, prompt, answer or raw error.
Only fixed field names and safe result values are set here:

```source-snippet
{"file":"backend/AgentCertBoss.Api/RequestTelemetry.cs","anchor":"activity?.SetTag(\"demo.event\", step);","lines":10}
```

The browser can read a fixed safe view of stored cloud rows, using the
server's managed identity. It never gets an Azure token or a free-form query
box. [Request logs](/monitor) clearly separates local prepared events from
rows read back from Azure. [Logging details](telemetry/events.md) explain
delivery delays, roles, privacy checks and cost limits.

## Tests and operational checks

| Evidence | What it proves | What it does not prove |
|---|---|---|
| `FoundryTests.CertificateClientSignsAssertionsAndUsesBothRealIdentityHops` | Signed assertion, certificate header, parent/child parameters and requested scope | Tenant acceptance of this issuer |
| `FoundryTests.ModelCannotExecuteUnexpectedToolsOrChangeTheRequestedAsset` | Model tool requests are bounded and checked before execution | General prompt-injection immunity |
| `FoundryTests.PersistedRealIdentityLifecycleUsesBothTransportsAndFailsClosedOnGraphErrors` | Encrypted PFX persistence, real local TLS, rotation state and explicit Graph errors, with fake cloud responses | Live Graph registration or token success |
| `ApiIntegrationTests.TokenEndpointChecksSignatureIssuerAudienceLifetimeRoleAndIdentity` | Actual API JWT authentication and authorization checks with test signing keys | Real Entra token acquisition |
| `tools/smoke-hosted.ps1` | Hosted password boundary and scripted real-mTLS lifecycle | Foundry certificate registration |
| Foundry view and operator helper | Live configured model invocation and safe identity/certificate evidence | Any step explicitly labeled blocked or pending |
| `RequestTelemetryTests` | Only approved fields are exported; caller credential markers and raw cloud text are excluded; interrupted requests fail visibly | A guarantee about every old log or every future change |

For trust boundaries, see the [architecture maps](architecture/diagram.md).
For remaining work, see [known issues](operations/known-issues.md). For running
costs and measured token usage, see [costs](cost/README.md).
