# Data flow and storage boundaries

This table follows each kind of data from its source to storage or another
service. Persistent data survives a server restart. Public certificate data is
not the same as a private key.

**Terms:** The runtime is the server code that runs the tool. A certificate
authority (CA) signs certificates. A certificate signing request (CSR) carries
the public key; RSA is the key algorithm. A Personal Information Exchange
(PFX) file is a protected bundle of a certificate and private key. Microsoft
Graph manages directory records. Entra issues T1, the parent blueprint's
token, and T2, the child agent's access token. A token is a signed proof of
access. Windows Data Protection API (DPAPI) protects the local password handoff.
JSON is the text format used for inventory files.

| Data | Created by | Where it goes | Persistent? |
|---|---|---|---|
| Shared password | Deployment operator | Private Key Vault; resolved only on the app server | Yes, secret; protected local handoff uses Windows DPAPI |
| Website session | App after password check | Encrypted Secure/HttpOnly cookie in the browser | Eight-hour absolute lifetime |
| Agent private key | Runtime RSA generation | Scripted runtime memory, or encrypted Foundry PFX under `/home/data/certboss/foundry` | Foundry PFX survives restart; scripted keys do not |
| CSR | Runtime | Local certificate service | Not a private key; public signed request |
| Public certificate | Demo CA | Inventory, authorized browser download, operator registration request to Graph | Yes, public inventory |
| Agent ID and blueprint ID | Foundry/Entra | Ignored operator state, validated runtime configuration and public inventory | Yes; IDs are not secrets |
| Certificate assertion | Server signs with private key | Entra token endpoint only | Short-lived; not logged or returned |
| T1 blueprint and T2 child tokens | Entra | Runtime memory and fixed downstream endpoints | Not returned to the browser or model |
| Tool result and asset ID | Runtime | Foundry model and browser | Foundry service may retain response state under its service policies |
| Public lifecycle events | Certificate service | JSON inventory and authorized website | Yes, bounded local event history |

## Certificate association is a separate trust step

A local record names an agent and its parent blueprint. That label does not
prove ownership. Entra must accept the public certificate on the real blueprint.
In the earlier corporate FDPO tenant, issuer policy rejected the demo
certificate. That record stayed `pending-registration`. The separate personal
deployment later passed registration and live checks. A proposed Graph key ID
alone is still not proof of registration.
See [the historical and current evidence](../operations/known-issues.md).

The Foundry runtime gets a new child token and checks that the maintenance
application programming interface (API) accepts it. Only then can that
runtime-owned certificate be used for Foundry mutual Transport Layer Security
(mTLS), a secure connection that checks certificates on both sides. A caller
cannot gain the same access just by writing an agent ID into a request.

## Transport and retention limits

Public HTTPS, encrypted web traffic, ends at App Service. Token and mTLS
maintenance calls start inside that server. mTLS uses a separate HTTPS
listener on loopback port 8443. Loopback means the connection stays inside
the server; it does not come through the public website.

The single-worker JSON inventory, encrypted PFX files and session-protection
keys persist on App Service `/home`. They are not a distributed database or
hardware security module (HSM), a device that protects keys. Foundry test requests contain made-up asset IDs only. Do not place
customer details in prompts, certificate metadata, logs or comments.
