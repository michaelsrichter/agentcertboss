# API reference and authentication

For external Graph, Entra and Foundry calls, certificate libraries and the
mock-vs-real boundary, see the [complete API and SDK inventory](authentication-stack.md).

The machine-readable contract is [openapi.yaml](openapi.yaml). On Azure,
certificate-management, scripted lab, Foundry lab, health and documentation
require a shared-password session. Locally they are loopback-only without
visitor sign-in. All management changes must originate from this website.

## Certificate and scripted-lab routes

| Route | Purpose |
|---|---|
| `POST /v1/certificates/enroll/csr` | Issue a public certificate from a signed CSR; never accept a private key |
| `GET /v1/certificates` | Filter public inventory by agent, blueprint or lifecycle state |
| `GET /v1/certificates/{certificateId}` | Read a public record |
| `POST /v1/certificates/{certificateId}/download` | Download public PEM/DER material only |
| `POST /v1/certificates/{certificateId}/renew` | Renew external-client certificates; Foundry-owned credentials must use Foundry rotation |
| `POST /v1/certificates/{certificateId}/revoke` | Retire/revoke; Foundry-owned records also attempt explicit Graph credential removal |
| `GET /v1/events` | Read public lifecycle events |
| `/v1/demo/status`, `enroll`, `call`, `reset` | Independent scripted mTLS demonstration, with synthetic IDs |
| `POST /v1/demo/{certificateId}/renew` | Scripted-runtime key rotation with overlap |

## Real Foundry routes

| Route | Behavior |
|---|---|
| `GET /v1/foundry/status` | Configured real identities, credential IDs, proposed Graph key IDs, registration states and known blocker |
| `POST /v1/foundry/enroll` | Generate/encrypt bootstrap or all-inactive recovery key; return pending public material, never automatic registration proof |
| `GET /v1/foundry/{id}/public` | Exact public enrollment/registration material for the operator |
| `POST /v1/foundry/{id}/verify` | Fresh certificate-token exchange and accepted maintenance API response before marking verified |
| `POST /v1/foundry/{id}/renew` | Issue replacement; fresh certificate-token precondition, managed-identity credential-only Graph PATCH/read-back; retain overlap and require verification |
| `POST /v1/foundry/{id}/register` | Retry an active pending credential using `{"signerCertificateId":"cert_..."}` for a different verified active signer; issue no new key |
| `POST /v1/foundry/{id}/graph-diagnostics` | Protected read-only bearer probes; return expected-audience/permission booleans, Graph status and request ID, never tokens |
| `POST /v1/foundry/call` | Real model/function/result round trip with bounded tool execution and safe evidence |

The call body is `{"certificateId":"cert_...","assetId":"P-103"}`.
A successful wrapper response means the model/tool round trip completed.
It does **not** mean authentication succeeded. Inspect `tool.token.statusCode`,
`tool.token.stage`, `tool.mtls.statusCode` and registration state.

An Entra token failure reports the actual token-endpoint status and says the
maintenance API was not called. Connection failures are errors, not invented
authorization denials. A failed mTLS handshake/connection returns
`tool.mtls.statusCode: 0` with an explicit **no HTTP response** stage. It is not
an HTTP status and must not be interpreted as success. Model calls incur real
token charges.

Personal certificate registration, automatic rotation/removal and both actual
API auth paths succeeded. Graph failures remain explicit; exact-key retries
must preserve and read back public credentials. This collection PATCH is
single-worker, not a distributed multi-writer transaction. The app allows 1,000 paid
model attempts per UTC month, including failures, then returns HTTP 429
`foundry_monthly_limit`. See [known issues](../operations/known-issues.md).

## Workload-authenticated maintenance routes

`GET /maintenance/actions?assetId=P-103` requires a valid Entra JWT with the
configured audience, agent identity and `Maintenance.Execute` role. A validated
workload token may reach this **exact route** without a visitor session.

`GET /maintenance/actions-mtls?assetId=P-103` requires a real client
certificate on the separate loopback TLS listener. It checks active inventory
and authorized runtime mapping. The same route on public HTTP cannot skip
website authentication by forging a header.

Common errors use `code`, `message` and `correlationId`. Upstream status is
reported explicitly; secrets, assertions and access tokens are not returned.
