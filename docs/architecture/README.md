# Architecture guide

Start with the [color architecture maps](diagram.md). They separate the
deployed website, Foundry model, identity boundary, public certificate
registration, private-key storage, and the two authentication paths.

Authentication proves who is calling. Authorization decides what that caller
may do. Microsoft Foundry hosts the agent's model and instructions. Microsoft
Entra Agent ID gives the agent a directory identity. A parent blueprint holds
the public certificate; the child Agent ID names the agent asking for access.

| Page | What you will learn |
|---|---|
| [Overview](overview.md) | What the demonstration does and who it helps |
| [Diagrams](diagram.md) | Deployment, certificate association, authentication and rotation |
| [Foundry and Agent ID benefits](foundry-benefits.md) | What each platform contributes and what it cannot guarantee |
| [Azure services](azure-services.md) | Where each component runs and why |
| [Data flow](data-flow.md) | Where keys, public certificates, metadata and tokens move |
| [Code tour](../code-tour.md) | Current-source excerpts for the certificate and authorization steps |
| [Known issues](../operations/known-issues.md) | Verified automatic Graph lifecycle, permission boundaries and historical FDPO policy |

The inherited template architecture decision records (ADRs) describe historical starting decisions.
[ADR 0009](../adr/0009-foundry-managed-prompt.md) records the actual Foundry
integration and how its object model differs from the original publishing plan.
