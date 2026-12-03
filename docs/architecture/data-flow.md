# Data flow and storage boundaries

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

A local inventory record names an agent and blueprint. Only successful
registration of the public certificate on that real blueprint establishes
Entra trust. FDPO currently rejects our demo issuer. The manifest therefore
remains `pending-registration`; a proposed Graph key ID is not a registered
credential. See [known issues](../operations/known-issues.md).

The Foundry runtime verifies a registered credential by obtaining a fresh
child token and having the maintenance API accept it. Only then can that
runtime-owned credential join the Foundry mTLS allowlist. Arbitrary enrollment
metadata cannot grant the same access.

## Transport and retention limits

Public HTTPS ends at App Service. Token and mTLS maintenance calls originate
inside the same host. mTLS uses a distinct HTTPS listener on loopback port
8443; it is not forwarded through public ingress.

The single-worker JSON inventory, encrypted PFX files and session-protection
keys persist on App Service `/home`. They are not a distributed database or
HSM. Foundry test requests contain synthetic asset IDs only. Do not place
customer details in prompts, certificate metadata, logs or comments.
