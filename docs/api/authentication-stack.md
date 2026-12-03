# Certificate and authentication APIs and SDKs

This is the inventory of interfaces **actually used by this demo**. A certificate
is a public identity document; the private key proves possession. An access
token is a different credential, issued by Entra for one API audience.

**API** means an interface software calls; an **SDK** is a library that helps
call it. **PKI** means the system of authorities, certificates and trust.
A **CSR** is a signed certificate request. A **JWT** is a signed token.
**mTLS** is a TLS connection where both client and server prove their identity
with certificates. **REST** means HTTP-based service calls. **PFX / PKCS#12**
is the encrypted file format used here for a certificate and private key.
**OIDC** is OpenID Connect, which publishes identity-service metadata.

## Two workspaces, one real certificate

The **Agent Cert Boss PKI console** is an original mock enterprise PKI
administration experience, inspired by the capabilities described on the
[EJBCA Enterprise product page](https://www.keyfactor.com/products/ejbca-enterprise/).
Its .NET demonstration CA really signs certificates, but **no EJBCA product,
REST service, SDK, HSM, OCSP responder or CRL distribution service is connected**.
There is no Keyfactor endorsement or product UI reproduction.

The separate **agent workspace** uses a real Foundry prompt agent, real Entra
child Agent ID, parent blueprint and customer-managed certificate. The runtime
generates the key and CSR, obtains the signed public certificate from the
demonstration CA, attaches its private key, and keeps the encrypted PFX on the
server. Only the public certificate is registered in the blueprint's
`keyCredentials`. The child does not receive a copy of the private key.

The table below separates provisioning, runtime management and workload
authentication. None of these operations puts a private key, password, signed
assertion or access token in the model prompt or browser response.

## External service interfaces

| Interface and operation | Caller and purpose | Source |
|---|---|---|
| Microsoft Graph `GET /v1.0/applications/{blueprintId}?$select=id,appId,keyCredentials` | Hosting managed identity reads and validates the exact specialized blueprint and all existing public keys | `AgentCertificateClient.ReadKeysAsync` |
| Microsoft Graph `PATCH /v1.0/applications/{blueprintId}/microsoft.graph.agentIdentityBlueprint` with `keyCredentials` | Hosting managed identity registers/removes an exact public key, preserving unrelated keys and reading back the complete result | `AgentCertificateClient.WriteKeysAsync` |
| Entra `POST https://login.microsoftonline.com/{tenantId}/oauth2/v2.0/token`, first exchange | Blueprint client signs a JWT assertion with its registered certificate private key. `fmi_path` selects the child; scope is `api://AzureADTokenExchange/.default`. The result is T1 | `BlueprintTokenAsync`, `Assertion` |
| Same Entra endpoint, second exchange | Child client uses T1 as its assertion, requesting `api://{apiAudience}/.default`. The result is the child's API bearer token T2 | `AgentTokenAsync` |
| Foundry `POST {projectEndpoint}/openai/responses?api-version=2025-11-15-preview`, `Foundry-Features: AgentEndpoints=V1Preview` | Hosting managed identity calls a versioned prompt-agent reference, receives one function request, and returns bounded tool evidence for the final answer | `FoundryAgentClient.ResponseAsync`, `RunAsync` |
| Entra OpenID Connect discovery and signing-key metadata for the configured tenant | ASP.NET Core JWT bearer middleware resolves issuer signing keys; the API validates issuer, signature, audience and lifetime, then checks child `oid` and `Maintenance.Execute` | `Program.cs`, `MaintenanceAuthorization.cs` |
| Azure Instance Metadata / managed identity token service, accessed through Azure.Identity | Azure platform supplies hosting identity access tokens for Graph and Foundry. This demo neither retrieves nor replaces its internal certificate credentials | `ManagedIdentityCredential`, scopes `https://graph.microsoft.com/.default` and `https://ai.azure.com/.default` |
| Azure Resource Manager API through Azure CLI / Bicep | Operator deploys App Service, managed identity, private Key Vault, monitoring and model infrastructure. This is deployment, not either workload flow | `infra/web-demo`, `tools/deploy-web.ps1` |
| Key Vault references resolved by App Service | Hosting platform resolves the CA/PFX password and website password material from the private vault; no application Key Vault SDK call is required | `infra/web-demo/main.bicep` |

Graph uses the explicit application permission
`AgentIdentityBlueprint.AddRemoveCreds.All`. **It is tenant-wide**, not scoped to
one blueprint. The runtime fixes its target and requires a fresh certificate
token before automatic rotation/removal, but that is an application control,
not an extra directory-enforced scope. Initial registration and all-expired
recovery use the operator's separate owner-authorized Graph session.

The recovery helper reads `/beta/applications/{id}` and
`/beta/servicePrincipals/{childId}` to confirm specialized object types and the
parent relationship, then updates the exact public-key collection. This
operator path is distinct from the runtime's documented v1.0 specialized PATCH.
The historical `addKey`/`removeKey` attempts are not the successful runtime path.

## Local API and TLS interfaces

| Interface | What really happens |
|---|---|
| `POST /v1/certificates/enroll/csr` | Validates the signed PKCS#10 CSR, RSA policy, subject and allowed SANs; issues a 30-day X.509 client certificate. It never accepts a caller's private key |
| `GET /v1/certificates`, `GET /v1/certificates/{id}`, download and events | Public certificate inventory, SHA-256 fingerprint, validity and lifecycle evidence. Metadata alone does not grant authorization |
| `POST /v1/foundry/enroll` | Runtime owns key generation, CSR, signed certificate and encrypted PFX; creates pending bootstrap/recovery registration, not a successful Graph result |
| `GET /v1/foundry/{id}/public` | Exact public certificate and proposed Graph key ID/payload for operator registration. No PFX download |
| `POST /v1/foundry/{id}/verify` | Fresh T1/T2 acquisition and accepted token API call are required before the runtime records `verified` |
| `POST /v1/foundry/{id}/renew`, `POST /v1/foundry/{id}/register` | New private key and CSR, or retry of the exact pending public key; requires a different verified active signer for automatic Graph work |
| `POST /v1/certificates/{id}/revoke` | Local retirement first, then Graph removal using a verified active replacement. A Graph failure remains explicitly pending |
| `POST /v1/foundry/call` | Invokes Foundry. Only the approved `check_maintenance` tool with the requested synthetic asset can execute. Returns independent Flow A and Flow B evidence |
| `GET /maintenance/actions?assetId=P-103` | Flow A: validates the child T2 bearer token. No certificate accompanies this HTTP API request |
| `GET https://127.0.0.1:8443/maintenance/actions-mtls?assetId=P-103` | Flow B: real TLS client-certificate handshake, server name/CA verification, client chain/validity, active local inventory and verified runtime mapping. No Entra access token is used in this path |
| `/v1/demo/*` | Optional scripted mTLS-only lab. Synthetic IDs are **not** registered Entra Agent IDs |
| `POST /login`, session cookie and logout | Shared website password for visitors. Separate from workload authentication and not a per-person identity/audit system |

The mTLS listener is **inside the App Service host**. This demo does not expose
a production external mTLS ingress or MCP server. The token maintenance route
is also called over loopback HTTP by the co-located runtime. An external
deployment must use HTTPS and a separately designed gateway/network boundary.
See the [complete OpenAPI contract](openapi.yaml).

## Libraries used in the running application

| Library / platform | Version / API | Use |
|---|---|---|
| .NET / ASP.NET Core | `net10.0` | Kestrel, HttpClient, TLS, JSON, hosting, rate limiting, cookie sessions |
| Azure.Identity | `1.17.1` | `ManagedIdentityCredential` in Azure, `AzureCliCredential` for local operator-backed development; Azure.Core `TokenCredential` and `TokenRequestContext` |
| Microsoft.AspNetCore.Authentication.JwtBearer | `10.0.0` | Bearer authentication, issuer/audience/signature/lifetime validation and OIDC metadata handling |
| Microsoft.IdentityModel / System.IdentityModel.Tokens.Jwt | Transitive dependencies locked by NuGet restore | `JwtSecurityToken`, `JwtSecurityTokenHandler`, `X509SigningCredentials`; signs the blueprint assertion and validates JWTs |
| System.Security.Cryptography | .NET runtime | `RSA.Create(2048)`, `CertificateRequest`, signed CSR verification, SAN/EKU extensions, SHA-256 fingerprints |
| System.Security.Cryptography.X509Certificates | .NET runtime | `X509Certificate2`, `X509Chain`, `CopyWithPrivateKey`, encrypted PKCS#12/PFX export/load, custom CA trust |
| System.Net.Http / System.Net.Security | .NET runtime | Raw REST requests, form-urlencoded token exchange, client certificates and server-certificate validation |
| ASP.NET Core Data Protection | ASP.NET shared framework | Protects shared-password website session keys; not the agent's certificate store |

Graph and Foundry calls use **HttpClient REST**, not Microsoft.Graph,
Azure.AI.Projects, Azure.AI.Agents or an OpenAI SDK. Workload token exchange is
explicit REST plus JWT signing, **not MSAL**, Microsoft.Identity.Web or
Microsoft Agent 365 SDK. There is **no EJBCA SDK** in this implementation.
Node.js and the frontend packages build/test static pages; they do not
perform certificate authentication in visitors' browsers.

## Lifecycle, ownership and production responsibilities

| Responsibility | This demonstration | Production integration work |
|---|---|---|
| Certificate authority | In-process mock CA, real cryptographic issuance | Connect an EJBCA enrollment adapter; define certificate/end-entity profiles, issuer trust, issuance authorization and renewal policy |
| Agent definition | Versioned Foundry prompt agent, bounded tool | Application owner controls tool schemas, model behavior, deployment and evaluations |
| Agent identity | Explicit real child-to-parent relationship and API role | Agent/blueprint owner manages sponsorship, approvals, least privilege and deprovisioning. The demo does not implement sponsor workflow |
| Private-key custody | Runtime owns encrypted server PFX; no browser/model export | Separate secrets, hardware-backed/non-exportable keys and stronger tenant/worker isolation |
| Authorization | Exact child and role for tokens; active inventory plus verified mapping for mTLS | Resource owners define per-agent and per-action policy; certificates do not automatically grant API rights |
| Rotation / revocation | Explicit enrollment, verification, overlap, retirement, Graph read-back | Scheduled pre-expiry rotation, external CA revocation infrastructure, propagation monitoring and recovery runbooks |
| Audit | Local lifecycle events, safe tool evidence and cloud request diagnostics | Central immutable, per-actor audit and privacy/retention controls. Shared website login cannot attribute individual visitors |

Already-issued bearer tokens may survive key removal until expiry. Direct mTLS
checks local inventory on each call. There is no claim of general
prompt-injection immunity: the runtime checks exactly one tool, one expected
asset and normal resource authorization.

Use the [HTML code tour](../code-tour.md) for build-extracted code and exact
public source-line links, and [architecture maps](../architecture/diagram.md)
for the trust boundaries. [Running costs](../cost/README.md) remain usage-based,
not a guaranteed hard spending cap.
