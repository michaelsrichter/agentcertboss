# Follow the key and the evidence

Only the public half goes to the certificate service. The private key belongs
to the hosted agent process from creation onward.

**Terms:** An application programming interface (API) accepts software
requests. A certificate authority (CA) signs public certificates. A certificate
signing request (CSR) carries a public key and proves possession of its matching
private key. A Personal Information Exchange (PFX) bundle holds a certificate
and private key together. Transport Layer Security (TLS) protects a connection;
mutual TLS (mTLS) checks certificates on both sides.

## From key creation to use

1. The visitor signs in to Certificate Agent Lab. Its host-only website cookie
   grants access to the portal, not maintenance API permission.
2. The portal sends a command to the configured Foundry-hosted .NET Agent
   Framework workload. If hosting is blocked or absent, it does not fall back
   to an in-process agent and claim success.
3. The hosted process creates a new RSA private key. It signs a CSR with that
   key. Only the CSR, public names, generic owner labels, and policy go across
   the network to Agent Cert Boss.
4. The generic CA validates the request and signs the public certificate.
   The response contains public certificate data only. No private key comes
   back, because the CA never had the consumer key.
5. The hosted owner joins the public certificate to its private key. One
   exact agent-owned Key Vault secret holds the password-protected PFX,
   password, and credential state. The new vault uses a public network endpoint
   with Entra role-based authorization. The old private vault is unreachable
   from this hosted deployment. This network gap does not change key ownership.
6. The owner registers the public certificate on the Entra parent blueprint.
   Microsoft Graph changes directory records.
   The chosen child Agent ID is a separate workload identity. This demo
   explicitly assigns a user-owned workload blueprint and child. Foundry's
   own platform-managed credential is not exported or replaced.
   A CSR name or owner reference cannot create this link.
7. Verification obtains fresh certificate-backed child access and checks it
   at the target. The target's own binding links the exact public certificate
   to the child identity. The CA does not keep that authorization mapping.
8. The model requests the approved maintenance tool. The tool uses the
   visitor-selected certificate and flow; the model cannot choose arbitrary
   URLs, keys, or device arguments.

## Flow A: private key to child token

The private key signs a short-lived assertion. Entra checks its public
certificate on the parent blueprint. The first request includes the child
`fmi_path` and returns T1. The second exchange returns T2 for the child and
the maintenance API audience, the intended recipient.

The hosted workload sends T2 over HTTPS to the remote maintenance endpoint.
The target validates issuer, signature, audience, expiry, required
`Maintenance.Execute` role, and allowed child identity. Neither a website
cookie nor the runtime's model-access identity substitutes for T2.

## Flow B: the same private key over network mTLS

The hosted workload presents the same certificate during a real TLS handshake
to the second app's network endpoint. It validates the server certificate.
This is not a loopback connection inside the certificate service.

The separate target host runs target mode of `backend/CertificateAgent`.
It is not the portal host and not another code project. The expected address
is `https://app-certagent-target-xdpj7n.azurewebsites.net`.

`CertificateTransport` adds the selected certificate to
`HttpClientHandler.ClientCertificates`. That handler performs the actual
client-certificate handshake. It does not send a made-up certificate header
or disable normal server-certificate validation.

App Service ends TLS and forwards the presented client certificate. The
application trusts that header only within its configured App Service edge
boundary. Local tests must not treat a caller-written header as a completed
TLS handshake.

The browser talks to the purple portal. Only the hosted server calls the
separate target, so visitors see no browser client-certificate prompt.
The portal and target reuse the existing B1 plan but remain separate hosts.

The target builds a chain to the configured demo issuer, checks dates and
client-authentication use, checks the current public inventory, and checks its
verified child-identity mapping. Both chain validation and application checks
matter. A copied public certificate cannot prove private-key possession.

## Rotation and retirement

A replacement gets a new key and CSR inside the hosted owner. Registration
and verification are explicit steps. The old certificate can overlap while
the replacement is tested. Retire only after a working replacement exists.

The agent app revokes the generic public record, updates its own target
binding, and removes the public directory credential. Failures stay visible.
Already-issued bearer tokens may work until they expire. Directory updates
may take time to reach every identity server.

## Who can see each value?

This table separates public evidence from secret material.

| Value | Owner or recipient | Never sent to |
|---|---|---|
| Consumer private key and PFX password | Hosted owner and its protected storage | CA, browser, model, request logs |
| CSR and public certificate | Hosted owner and generic CA | No private-key material is included |
| Owner name, use case, reference | Generic CA inventory | Not used as directory authorization |
| Parent and child identity mapping | Agent app and target | Generic CA policy engine |
| Entra assertions and access tokens | Hosted client, Entra, intended API | Browser, model, safe request logger |
| Flow outcome, trace ID, span ID, portal link | Browser evidence panel | Does not itself prove cloud ingestion |
| Model task and bounded result | Configured model | Contains no keys or bearer tokens |

## Check the stored trace

Each selected flow returns its own trace and span identifiers when available.
The evidence panel labels **Open Flow A in Azure Monitor** and
**Open Flow B in Azure Monitor** separately. Skipped flows stay “Not run.”

Azure sign-in and workspace permissions are required. Wait for cloud ingestion,
then inspect the matching records. A returned trace ID or local prepared event
does not prove Azure Monitor has stored anything.

## What the live checks showed

On 3 December 2026 the hosted owner created a CSR, enrolled it through the
generic CA, registered the public certificate on the user-owned blueprint,
and freshly verified the child identity. Flow A and real network mTLS
Flow B returned HTTP 200. Exact decoded Azure Monitor link queries each
selected one stored flow span.

A replacement was then registered and verified. After the first certificate
was retired, its fresh token request returned 401 and its mTLS call returned
403. The browser later checked the replacement and received 200 for both.
A public `X-ARR-ClientCert` header without TLS key possession returned 401
at the target.

The browser run's complete stored trace had four spans: three approved
custom request rows and a standard SDK tool-metadata row without `demo.event`.
The fixed log view intentionally returns only the approved three.
The framework receives public tool results, not keys, tokens, or certificate
blobs. That boundary does not mean every platform row has only eight fields.
See the [trace IDs, span IDs, and checked privacy limits](../telemetry/events.md#recorded-live-evidence-3-december-2026).
