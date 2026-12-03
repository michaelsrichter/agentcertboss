# Documentation

This folder is the source of truth for the demo. The root README is a short
start guide.

New to certificates? Start with **What the app does**, then follow the
**Code tour**. Open the API inventory only when you need exact service calls.
An application programming interface (API) handles requests from software.
A software development kit (SDK) is a library that helps make those calls.
An architecture decision record (ADR) explains a design choice.

The standards table is a technical checklist, not a live test. Bicep defines
Azure resources as code. Managed Identity lets the app call Azure without
keeping an Azure password. Private Link provides a private service connection.
Mutual Transport Layer Security (mTLS) checks certificates on both sides of a
secure connection. Continuous integration (CI) runs tests when code changes.
The linked pages explain each check and its limits.

| Topic | Page |
|---|---|
| What the app does | [Architecture overview](architecture/overview.md) |
| Request flow | [Architecture diagram](architecture/diagram.md) |
| Platform benefits | [Foundry and Agent ID](architecture/foundry-benefits.md) |
| Certificate implementation | [Code tour with build-time excerpts](code-tour.md) |
| Running costs | [Costs and usage estimates](cost/README.md) |
| Azure status | [Azure services](architecture/azure-services.md) |
| Data handling | [Data flow](architecture/data-flow.md) |
| HTTP contract | [OpenAPI contract](api/openapi.yaml) |
| Certificate/authentication stack | [Every API and SDK used](api/authentication-stack.md) |
| Identity checks | [Authentication](security/auth.md) |
| Private keys | [Secrets](security/secrets.md) |
| Threats and gaps | [Threat model](security/threat-model.md) |
| Rate limits | [Rate limiting](security/rate-limiting.md) |
| Privacy | [Privacy](security/privacy.md) |
| Lifecycle events | [Telemetry](telemetry/events.md) |
| Local health check | [Health](health/README.md) |
| Deployment and blockers | [Known issues](operations/known-issues.md) |
| Web views and demo flow | [Web demo guide](operations/web-demo.md) |
| Azure deployment evidence | [Azure readiness](operations/azure-readiness.md) |

## Standards status

| Standard | Status | Notes |
|---|---|---|
| Azure deployment | ✅ | Personal Richter Cloud 150Credit; Central US website and East US 2 dedicated Foundry. See [readiness](operations/azure-readiness.md). |
| Bicep | ✅ | B1 App Service, private vault networking, dedicated Foundry, monitoring and budget provisioned. |
| Managed Identity | ✅ | Both private Key Vault password references resolve with the site's identity. |
| Private Link | ✅ | Vault public access disabled; private endpoint, DNS and B1 outbound VNet integration provisioned. |
| No private keys in source | ✅ | Local PFX files are stored outside the repository and ignored by Git. |
| No personal contact details | ✅ | The API requires sponsor aliases and rejects email addresses. |
| Backend line coverage of at least 70% | ✅ | CI enforces the line coverage threshold. |
| Frontend line coverage of at least 60% | ✅ | UI interaction tests enforce the threshold; no AI service calls in tests. |
| Real local mutual TLS | ✅ | Allow, rotation overlap, retirement denial, and reset verified. |
| Served documentation | ✅ | Every Markdown page is built into navigable HTML. Four color SVG maps, tables, source-extracted code tour and cost pages support mobile and dark mode. |
| Release stamp and footer | ✅ | Shared build date/revision, personal public repository link and exact source-line links in the HTML code tour. |
| Real Foundry prompt agent | ✅ | Dedicated project and agent/version; real model invocation requested the bounded maintenance function. |
| Real Entra Agent ID | ✅ | Graph confirms specialized child identity, real parent blueprint and ownership. |
| Blueprint certificate registration | ✅ | Public bytes read back from Graph; actual child-token API and same-certificate mTLS returned HTTP 200. |
| Certificate lifecycle | ⚠️ | Automatic registration, overlap and removal use the documented credential-only PATCH. No unattended expiry scheduler; all-expired recovery needs explicit operator registration and verification. |
| Per-IP rate limit | ✅ | The API allows up to 60 requests per minute per source IP. |
| Public source release | ✅ | Reviewed MIT snapshot at [michaelsrichter/agentcertboss](https://github.com/michaelsrichter/agentcertboss); secrets, local state and workplace evidence excluded. See [ADR 0008](adr/0008-public-source-license.md). |

## Decisions

| ADR | Decision |
|---|---|
| [0007](adr/0007-dotnet-direct-mtls.md) | Use .NET to terminate mTLS at the API. |
| [0008](adr/0008-public-source-license.md) | Historical template publication decision and current MIT license clarification. |
| [0009](adr/0009-foundry-managed-prompt.md) | Managed Foundry prompt agent, bounded protocol adapter and newer Agent ID object model. |

Older inherited template ADRs are historical context; current implementation
and active limitations are described above and in [known issues](operations/known-issues.md).
