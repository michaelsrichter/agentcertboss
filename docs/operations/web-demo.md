# Web demo guide

The website has a mock **Agent Cert Boss PKI console**, an independent scripted
mTLS lab, a separate real **Agent workspace**, health and formatted HTML documentation
library. Open [AgentCertBoss](https://app-certboss-personal-xdpj7n.azurewebsites.net)
and enter the shared password. No visitor Microsoft account is needed.

## Start locally

Requires .NET 10, Node.js 24, npm and PowerShell 7. From the project root:

```powershell
Push-Location .\frontend
npm ci
Pop-Location
$env:CERT_CA_PASSWORD = Read-Host 'Local CA password' -MaskInput
$env:CERT_DEMO_ENABLED = '1'
.\tools\project.ps1 dev
```

Open `http://127.0.0.1:8088/`. Local mode is loopback-only. It does not
automatically enable Foundry or import cloud credentials. Do not expose local
unauthenticated management routes to a network.

## Scene 1: understand issuance and association

Open the **PKI console**. It is an original mock enterprise PKI screen inspired
by the public EJBCA Enterprise capability list. No EJBCA product is connected.
The demonstration CA signs real certificates. Inventory and lifecycle events
are real; they do not prove Entra registration by themselves.

Open **Agent workspace**. Follow the key/CSR, signed certificate, encrypted
runtime PFX and public-key blueprint registration stages. The same fingerprint
connects the stages and both flows. The child identity is separate from the
parent blueprint; the private key stays in the server runtime.

## Scene 2: optional scripted mTLS allow and denial

1. Open **Scripted mTLS lab** and create a certificate.
2. Run a check for synthetic pump `P-103`.
3. The runtime presents its client certificate on a real TLS connection to
   `127.0.0.1:8443`. Both sides verify certificate trust.
4. The API checks chain, validity, active inventory and runtime ownership.
   The active certificate returns HTTP 200.
5. Rotate the credential and check both during overlap. Retire the old one;
   a repeat call returns HTTP 403 even before its expiry date.

This lab is scripted, with synthetic identity IDs and memory-only keys.
Restart loses those keys. Reset retires its own active certificates and
forgets keys without deleting public audit records. It does not affect
Foundry credentials.

## Scene 3: real Foundry agent and actual identity evidence

Open **Agent workspace**. The page shows the configured project endpoint,
agent/version, real Entra Agent ID, parent blueprint, certificate fingerprint,
expiry, proposed Graph credential ID and explicit registration state.

Foundry runs the real prompt agent. The model requests `check_maintenance`;
the server validates the tool request and attempts both auth paths. The
model receives safe tool output and explains the observed result. Technical
details show actual response IDs, tool call IDs, per-stage status and measured
model token usage. No hidden reasoning, access tokens or private keys are
shown.

**Verified personal flow:** the real blueprint contains the public certificate.
Certificate-backed child-token API and same-certificate mTLS calls returned
HTTP 200. Automatic credential-only PATCH replacement, overlap and old-key
removal were verified; the removed certificate returned fresh-token 401 and
mTLS 403. The managed identity's explicit credential-management permission
is tenant-wide, not blueprint-scoped; the child has no Graph write grant.
Failures remain explicit, and no background expiry scheduler is deployed.
See [exact evidence and remaining limits](known-issues.md).

An Entra token-endpoint failure is labeled separately from a maintenance API
response. If no token is issued, the token-protected API was not called.
Failed-auth runs still use the Foundry model and incur token charges.

## Scene 4: explain the architecture and code

Open **Technical documentation** from the footer. Every Markdown document in
`docs` is published as a formatted HTML page with navigation and a table of
contents. Start with:

- [Color system and authentication maps](../architecture/diagram.md).
- [Foundry and Agent ID benefits](../architecture/foundry-benefits.md).
- [Code tour with current-source excerpts](../code-tour.md).
- [Certificate/authentication API and SDK inventory](../api/authentication-stack.md).
- [Costs and estimates](../cost/README.md).

Diagrams have full-size SVG links, keyboard-scrollable viewports and numbered
text alternatives. Pages support light/dark themes and phone widths.

## Personal Azure access and persistence

The deployment uses **Richter Cloud 150Credit**, a separate personal tenant.
The website is Central US and its dedicated Foundry account is East US 2.
Use `tools/copy-demo-password.ps1` to copy
the protected password handoff, then clear the clipboard after pasting.
Share the password separately from the URL. Sign out after use.

The personal cloud journey includes real Foundry certificate authentication.
The independent scripted lab remains a separate demonstration.

Key Vault is private-only and reached by managed identity over VNet/Private
Link. The public App Service TLS edge does not forward an external agent's
client certificate. The demonstrated mTLS is inside the host.

One worker is required. Public inventory, encrypted CA and Foundry PFX files
survive restarts; scripted keys do not. All password holders share demo state.

## Repeatable checks

| Command | Purpose |
|---|---|
| `tools/project.ps1 test` | Deterministic API, certificate, token, model-tool and UI tests; no paid model calls |
| `tools/project.ps1 lint` | Formatting, syntax and repository guidance |
| `tools/smoke-web.ps1` | Isolated local scripted mTLS lifecycle |
| `tools/smoke-hosted.ps1` | Live password boundary and hosted scripted mTLS lifecycle |
| `tools/foundry-operator.ps1 -Action Status` | Public configured identities and credential states, using protected password handoff |
| `tools/foundry-operator.ps1 -Action Call -CertificateId <id>` | Real, paid Foundry invocation with actual tool results |
| `tools/foundry-operator.ps1 -Action Recover` | Issue a pending key only when all earlier runtime certificates are inactive; then Register and Verify the exact returned ID |

The operator's `Bootstrap`, `Register` and `Remove` actions change only public
Graph credentials using the owner's delegated access. The defaults select the
personal subscription. Use exact certificate IDs for reconciliation and keep
the replacement verified before removing the old key. See [deployment](deploy.md).
