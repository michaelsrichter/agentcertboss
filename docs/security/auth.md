# Authentication across the two projects

**Authentication** proves who is calling. **Authorization** decides what that
caller may do. A certificate proves key ownership; its label cannot grant an
API permission. An application programming interface (API) handles software
requests.

## Two visitor sessions

The green certificate portal and purple agent portal each use the shared demo
password. Their encrypted, Secure, HttpOnly, SameSite=Strict cookies have
different names and stay on their own host. Visitors need no Microsoft account.
Login and logout validate an antiforgery form token. Cross-origin writes are
rejected. Password changes invalidate older sessions after restart.

Password holders share the demo state and can change certificates. Do not put
real identities or confidential data in this demonstration.

## Generic certificate service

AgentCertBoss accepts only public certificate signing requests (CSRs). Its
owners are generic services, devices or automation jobs. It has no model,
Foundry endpoint, Agent ID, blueprint, maintenance permission or private client
key.

Machine calls use a separate Entra API audience. Entra is Microsoft's identity
service. The service validates token signature, issuer, audience and expiry.
It also requires an exact configured caller object ID and one of these roles:

| Caller | Permission |
|---|---|
| Hosted runtime | `Certificates.Manage`: issue, renew, read and retire |
| Maintenance target identity | `Certificates.Read`: GET public issuer and records only |
| Visitor cookie | Shared demonstration administration |

A read-only token cannot issue or retire a certificate. A machine token does
not unlock browser pages, reference documents or health routes.

## Platform identity is not the certificate workload identity

Foundry creates a platform-managed blueprint and identity for the hosted
runtime. `DefaultAzureCredential` obtains that identity's Azure tokens. The
platform's hidden credentials are not exported or replaced.

This demonstration explicitly assigns a separate, user-owned Entra workload
blueprint and child Agent ID to the certificate consumer. Only that blueprint
gets the CA-issued public client certificate. The child has the existing
`Maintenance.Execute` permission. This is the identity demonstrated in Flow A,
not a claim that the platform's own blueprint authenticates with our certificate.

## Flow A: certificate to Entra token

The private key signs a short-lived assertion for the assigned parent
blueprint. `fmi_path` selects the child. Entra returns T1; the child exchanges
T1 for a maintenance access token, T2. The remote API validates signature,
issuer, audience, expiry, exact child `oid` and `Maintenance.Execute`.
No private key is in either token.

## Flow B: real network mutual TLS

The hosted .NET process attaches the same certificate and private key to its
HTTPS client. Mutual Transport Layer Security (mTLS) proves key ownership while
the network connection opens. This is not a loopback call or a certificate
copied into a header by the client.

The separate target App Service terminates TLS and supplies the client
certificate through its protected forwarding boundary. Direct public Kestrel
access is not supported. The app independently checks certificate chain, dates,
client-authentication usage, current public inventory and an exact verified
public-key-to-child mapping.

Only the platform runtime identity with `AgentRuntime.Manage` can publish that
mapping, after a fresh Flow A authorization check. A maintenance workload token
cannot change it. The mTLS request itself uses no Entra bearer token.

## Credential lifecycle authority

The hosted platform identity has Graph's credential-only
`AgentIdentityBlueprint.AddRemoveCreds.All`. This permission is tenant-wide.
The fixed user-owned blueprint target is an application control, not an
Entra-enforced scope. Initial registration is an explicit operator action.
Rotation preserves unrelated public keys and verifies the collection by reading
it back. Another verified, active key is required to retire the old key.

Use one controller and one shared Foundry session. No distributed writer lock,
automatic renewal scheduler, hardware key protection or live EJBCA revocation
service is implemented. An already-issued token can remain valid until expiry.
