# Present the certificate workflow

Use the two separate browser windows. Green means the generic certificate
service. Purple means the certificate-owning agent. Share the password
separately; visitors need no Microsoft account.

## 1. Show the green certificate portal

Explain that a certificate authority (CA) signs public certificates for many
use cases: services, devices and automation. It knows no Foundry project or
Entra blueprint. A certificate signing request (CSR) carries a public key.
It never carries the consumer's private key.

The portal accepts a signed CSR and displays public inventory, validity,
renewal overlap and retirement. It is an original mock, not a live EJBCA
installation. Do not describe the mock controls as real Keyfactor integration.

## 2. Open the purple agent lab

The .NET Microsoft Agent Framework agent runs in Foundry Agent Service.
The web portal only forwards commands. Follow the workflow map:

1. The hosted process creates a private key and CSR.
2. The generic CA returns the signed public certificate.
3. The runtime protects its key in its own Key Vault secret.
4. Register the public certificate on the assigned user-owned parent blueprint.
5. Verify a fresh child token at the remote API.

The platform's managed identity has a separate job: reach the model, generic
PKI API, protected storage, Graph and Monitor. The demonstration does not
replace its hidden platform credentials.

## 3. Compare the two real checks

**Flow A:** the certificate signs an assertion. Entra issues T1 and then a child
workload token, T2. The remote API checks that token's identity and permission.

**Flow B:** the same private key proves ownership during a network mutual TLS
connection. The API checks trust, dates, current inventory and the verified
public mapping. This request has no Entra bearer token.

Use separate flow buttons or run both. Read each returned HTTP result before
the model's explanation. A wrapper 200 or one successful flow does not prove
the other succeeded.

## 4. Open actual evidence

Each flow includes an OpenTelemetry trace ID, span ID and Azure Monitor link.
The links select that run and step, not a generic dashboard. Azure sign-in and
workspace read permission are required. Allow a few minutes for new rows.
The safe in-app Request logs view is another read-back path.

HTTP 401 or 403 is an observed denial. A failed TLS connection has no HTTP
response. Do not call it HTTP 0, success, or an invented 403.

## 5. Show a deliberate denial

Create and verify a replacement before retiring the first key. Then select
the retired key and run again. Fresh token acquisition should be denied, and
the direct certificate request should be blocked. Already-issued tokens can
remain valid until they expire.

Before any meeting, verify current validity and run both flows. There is no
background renewal job. Do not assume that yesterday's success is current.
