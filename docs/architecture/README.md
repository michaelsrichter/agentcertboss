# Architecture guide

Two applications have different jobs. The generic certificate service signs
public certificates. The hosted agent owns its private key and uses the
certificate for two access checks.

Start with the [system diagram](diagram.md). It is a design map, not evidence
that a hosted agent is running. Check the agent website's reported hosting
state and the returned evidence from a new run.

The [3 December 2026 live evidence](../telemetry/events.md#recorded-live-evidence-3-december-2026)
records hosted enrollment, both successful access flows, exact Azure Monitor
link queries, replacement and retirement, and an old-key denial. It is
recorded proof of those runs, not a guarantee of future access.

These pages explain the boundaries and the code behind them.

| Page | What it explains |
|---|---|
| [Overview](overview.md) | The two projects, owners, and separate websites |
| [System map](diagram.md) | Public certificate issuance and both access flows |
| [Data flow](data-flow.md) | What crosses the network and who keeps each key |
| [Azure services](azure-services.md) | Hosting, protected storage, identity, and monitoring |
| [Foundry and Agent ID](foundry-benefits.md) | Why hosted code and workload identity are different |
| [Code tour](../code-tour.md) | Current source excerpts extracted during the build |
| [API inventory](../api/authentication-stack.md) | Separate certificate and agent contracts |
| [ADR 0011](../adr/0011-two-project-boundary.md) | Why this replaces the combined application |

Earlier architecture decisions remain historical records. The live checks
now verify the hosted process and selected flows; the diagram alone does not.
Current operations and platform limits are tracked in
[known issues](../operations/known-issues.md).
