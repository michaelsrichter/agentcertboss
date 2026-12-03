# Agent ID Certificate Management PoC

Start with `AgentCertBoss Agent ID Certificate Management PoC Plan.md`.

Repository constraints:

- Source template: `https://github.com/mcaps-us/eps-demos-template`
- Build approach: use the template's included skills/scaffolding
- Destination repo: `github.com/michaelsrichter` with public visibility
- Execution mode: headless automation only (API/Bicep/az CLI/GitHub CLI/scripts), no required browser UX path

Assets:

- `architecture-sequence.mmd` - Mermaid sequence diagram showing Pattern A (cert-to-Entra token) and Pattern B (direct mTLS).
- `architecture-sequence.md` - Markdown-renderable Mermaid diagram for VS Code and Obsidian.
- `demo-runbook.md` - demo talk track and build/run checklist.
- `implementation-backlog.md` - implementation milestones.
- `mock-agentcertboss-openapi.yaml` - mock AgentCertBoss Certificate Management API contract.
