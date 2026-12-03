# Agent certificate lifecycle demo

The working checkout is `C:\src\agentcertboss`, outside OneDrive.
Public source: [michaelsrichter/agentcertboss](https://github.com/michaelsrichter/agentcertboss).
Local passwords, private keys, deployment state, dependencies and generated
artifacts are not uploaded. The public release starts from a reviewed MIT
snapshot; historical private template/deployment work is not public history.
The original planning files are preserved under [specification](specification/README.md).

This proof of concept issues short-lived client certificates from a local
certificate authority. It records certificates and lifecycle events in a JSON
file outside the source tree. A maintenance API demonstrates two ways to check
an agent's identity.

**Pattern A** checks a Microsoft Entra access token. Entra is Microsoft's
identity service. The token must have the `Maintenance.Execute` role and the
configured agent identity claim.

**Pattern B** checks a client certificate during a mutual TLS (mTLS)
connection. The API checks that the certificate chains to the local demo
authority and is still active in the inventory.

The website includes certificate management, a scripted real-mTLS lab and a
real Foundry prompt-agent view with a distinct Entra Agent ID and blueprint.
The default **Agent Cert Boss** console is an original EJBCA-inspired **mock**
PKI administration screen, not an EJBCA product integration. The separately
designed **agent workspace** makes key/CSR generation, public certificate
registration on the parent blueprint, and both certificate flows explicit.
The private key stays in the server runtime; the child has a separate identity
and explicit API role. Neither the browser nor Foundry model receives it.
The scripted lab demonstrates allow, rotation and retirement denial.
The real Foundry agent uses a certificate registered on its parent blueprint.
Live child-token API and same-certificate mTLS calls returned HTTP 200.
Automatic Graph registration, overlap and old-key removal were verified using
the documented credential-only blueprint PATCH operation. The removed key
then returned fresh-token 401 and mTLS 403. The hosting managed identity holds
the explicit credential-only Graph permission, which is tenant-wide, not
blueprint-scoped. Exact-key retry and last-key retirement protection are
implemented. [Evidence and limits](docs/operations/known-issues.md).

The app runs in **Richter Cloud 150Credit**, a separate personal tenant, with
Central US hosting and East US 2 Foundry:
[AgentCertBoss](https://app-certboss-personal-xdpj7n.azurewebsites.net).
Visitors use a shared demo password, not an Entra account. Run
`.\tools\copy-demo-password.ps1` to copy the securely stored password.
Fresh keys and identities avoid the former FDPO issuer restriction without
changing corporate policy. Light-use cost is estimated at USD 25-35/month,
not guaranteed capped; see [costs](docs/cost/README.md).
See [Azure readiness](docs/operations/azure-readiness.md).

## Quick start

1. Install .NET 10, Node.js 24, and PowerShell 7. Run `npm ci` from `frontend`.
2. Set a local password for the mock certificate authority:

   ```powershell
   $env:CERT_CA_PASSWORD = Read-Host 'Local CA password' -MaskInput
   $env:CERT_DEMO_ENABLED = '1'
   ```

3. Build and start the web app and API:

   ```powershell
   .\tools\project.ps1 dev
   ```

The mock API listens on `http://127.0.0.1:8088`. Its mTLS endpoint listens on
`https://127.0.0.1:8443`. The local certificate authority and inventory are
stored outside the repository under the current user's local application data.
Open `/` for inventory, `/agent` for the scripted lab, `/foundry` for the
real configured agent, `/reference` for HTML documentation and `/status` for health.
The [web demo guide](docs/operations/web-demo.md) explains the full journey.

## Project commands

```text
.\tools\project.ps1 dev      Build the web assets and run the full app
.\tools\project.ps1 test     Enforce backend 70% and frontend 60% line coverage
.\tools\project.ps1 lint     Check formatting and project guidance
.\tools\project.ps1 deploy   Attempt the authenticated Azure deployment
.\tools\smoke-web.ps1        Verify real local mTLS and client lifecycle
```

GNU Make is not installed in the current Windows environment. The PowerShell
script provides the same commands. See
[known issues](docs/operations/known-issues.md) for remaining integration limits.

## Documentation

The [docs folder](docs/README.md) is the source of truth. Start with the
[architecture](docs/architecture/overview.md), [API contract](docs/api/openapi.yaml),
and [known issues](docs/operations/known-issues.md).
Every Markdown page is built as formatted HTML, including four color SVG
architecture maps, Foundry/Agent ID benefits, current-source code excerpts
with exact GitHub source-line links, a complete
[certificate/authentication API and SDK inventory](docs/api/authentication-stack.md)
and cost pages. The live library is under `/reference/docs/index.html`.
