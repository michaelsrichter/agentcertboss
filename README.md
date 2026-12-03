# Certificate service and hosted agent

Two independent .NET projects make the trust boundary visible:

| Project | Job | Web experience |
|---|---|---|
| `backend/AgentCertBoss.Api` | Generic certificate lifecycle service. Signs certificate signing requests (CSRs), stores public records, renews and retires certificates. No Foundry or agent code. | [Green PKI portal](https://app-certboss-personal-xdpj7n.azurewebsites.net) |
| `backend/CertificateAgent` | Microsoft Agent Framework agent hosted in Foundry Agent Service. Owns the client key, requests a certificate, manages its assigned Entra workload credential, and calls a separate API. | [Purple agent lab](https://app-certagent-personal-xdpj7n.azurewebsites.net) |

The second project has three deployment roles: the real Foundry runtime, a
password-protected web portal that forwards commands, and a separate maintenance
API. The portal does not run the agent's certificate checks locally.

The same certificate supports two real checks: a signed assertion obtains an
Entra workload token, and a network mutual Transport Layer Security (mTLS)
connection proves ownership of the private key directly. Each result includes
its OpenTelemetry trace ID and an Azure Monitor query link. Azure sign-in and
workspace access are required to open those links.

The mock certificate portal is inspired by public EJBCA concepts. It is not a
live EJBCA integration. The certificate authority (CA) signs real demo
certificates, but it knows no Agent ID, blueprint, model, or Foundry endpoint.
It receives a public CSR, never the consumer's private key.

## Run and release

Source belongs in `C:\src\agentcertboss`, not OneDrive. The public MIT repository
is [michaelsrichter/agentcertboss](https://github.com/michaelsrichter/agentcertboss).
Passwords, private state, generated output, dependencies, and workplace evidence
are excluded.

Use .NET 10, Node.js 24 and PowerShell 7. From `frontend`, run `npm ci`.
The shared commands are:

```powershell
.\tools\project.ps1 dev
.\tools\project.ps1 test
.\tools\project.ps1 lint
.\tools\project.ps1 deploy
```

For the agent, configure the existing personal Foundry project in the ignored
azd environment. The root `azure.yaml` deploys a .NET hosted agent, not a prompt
agent. `FAKE_AI=1` selects a clearly labeled deterministic model for tests.
No live model is called by continuous integration.

Both portals use the shared demo password with separate host-only cookies.
Visitors need no Microsoft account. `tools/copy-demo-password.ps1` copies the
Windows-protected operator handoff without printing the password.

## Documentation

Start at the [documentation index](docs/README.md), [architecture](docs/architecture/overview.md),
[code tour](docs/code-tour.md), and [deployment guide](docs/operations/deploy.md).
Canonical Markdown becomes formatted HTML in both portals, including colored
workflow maps, extracted code with exact GitHub links, API inventory and costs.
The [issue log](docs/operations/known-issues.md) separates historical failures
from current limits. This remains a demonstration, not production PKI.
