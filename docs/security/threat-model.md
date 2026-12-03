# Threat model

This page lists the main ways the local proof of concept could be misused.

| Threat | Current protection | Remaining gap |
|---|---|---|
| A caller submits a forged CSR | The certificate authority verifies the CSR signature and checks its key, subject, and SAN; hosted management requires the shared password. | Local management is loopback-only without user sign-in; all hosted password holders have equal management power. |
| A caller presents an unrelated client certificate | Kestrel checks chain and active inventory; Foundry credentials also require runtime ownership and verified certificate-token API acceptance. | This is local inventory enforcement, not a live Graph query on each mTLS call. |
| A revoked certificate calls the mTLS route | The API checks local status for each request. | This does not revoke a TLS connection that is already open. |
| A private key is committed to source | The CLI stores encrypted PFX files outside the repository; Git ignores PFX files. | Users must keep the passphrases out of logs and shell history. |
| Public traffic abuses the service | Local mode is loopback-only; hosted management uses shared-password sessions and API rate limits. Login has a host-wide limit. | Shared-password holders have equal control; public abuse can consume demo capacity. |
| Password guessing or cross-site login | Generated random password, ten login submissions per minute, antiforgery tokens and constant-time hash comparison. | A shared password can be redistributed; there is no per-person identity. |
| Stolen session | Encrypted/authenticated Secure, HttpOnly, SameSite=Strict cookie, eight-hour expiry, invalidation after password rotation and restart. | Host/storage administrators can access session-protection material. |
| Public access to secrets | Private-only Key Vault, private DNS/endpoint and managed-identity VNet access. | Initial encrypted Windows handoff and clipboard require careful handling. |
| The model asks for another tool or asset | Exact tool count/name and matching asset are checked before execution; fixed endpoints only. | This bounded tool is not a general prompt-injection defense. |
| A local row falsely claims Agent ID membership | Runtime ownership and live certificate-token API verification are required for Foundry mTLS authorization. | Protect host state and keys; a host administrator remains trusted. |
| Graph removal fails | Local retirement is immediate; `removal-pending` remains and the API returns an error. A verified replacement can retry exact-key removal and confirm absence. | Issued tokens may outlive credential removal; unresolved conflicts need explicit reconciliation. |
| Hosting managed identity is compromised | Only the explicit credential-only Graph permission is granted; the app fixes its target and requires fresh certificate authentication before writing. | The permission is tenant-wide. An attacker using the managed identity directly is not constrained by the app's fixed target or certificate precondition. |
| Another controller edits credentials concurrently | Existing public keys are preserved, ETag/If-Match is used if supplied, and read-back is bounded and checked. | Without a Graph ETag this is not a distributed transaction. Do not run concurrent portal/operator mutations or multiple workers. |
| A leaked server key signs new assertions | Encrypted PFX, server-only key custody, short certificate lifetime. | PFX is not HSM-backed; the demo CA and Foundry PFX share a password. |

This code is a local demo, not a production certificate authority or
authorization service.
