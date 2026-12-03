# ADR 0008: Source publication and historical template restrictions

This architecture decision record (ADR) preserves the source-sharing decisions
in date order. Earlier restrictions below are historical. The final section
records the explicit public-source request. A repository stores source code
and its history. MIT is the name of the current open-source license.
Resource IDs identify cloud objects; they are not passwords or private keys.

- Status: superseded by explicit personal public publication on 2026-12-03
- Date: 2026-10-21
- Context: The requested output is public, but the required source template is marked Internal and its README limits the license to internal Microsoft EPS use.
- Decision: Keep the template-based work local and do not create or publish a public repository until publication rights are confirmed or an approved public template is selected.
- Consequences:
  - The local implementation can continue using the required template.
  - The public delivery requirement remains blocked.
  - This repository does not copy tenant-specific identifiers or private configuration.

## Current clarification

The current source `LICENSE` is MIT, copyright Microsoft EPS AI. The earlier
internal-only template description is not the current license. The personal
deployment was explicitly authorized; no public source repository was requested
or created. Public resource IDs are documented as evidence, while passwords,
tokens, private keys and ignored deployment state remain private.

## 2026-11-02 - requested GitHub sync and local relocation

The user requested moving all source out of OneDrive and syncing it with
GitHub. The complete checkout now lives at `C:\src\agentcertboss`.
The original specification files moved into the source-only `specification` directory.

Sync to the private repository `mrichter_microsoft/agentcertboss`. The current
request authorizes GitHub storage, not a change to public visibility. Private
visibility is a conservative exception while the source and deployment
documentation contain tenant-specific evidence. The MIT license is unchanged.
The original template remote is retained as `upstream`; `origin` points to
the dedicated project, so project commits cannot accidentally update the template.
Passwords, encrypted key files, ignored operator state, dependencies and build
outputs remain local and are intentionally excluded from GitHub.

## 2026-12-03 - personal public source release

The user explicitly requested a public repository under `michaelsrichter`
for sharing the implementation. Publish the reviewed MIT source snapshot as
`michaelsrichter/agentcertboss`; retain license and attribution. Do not copy
private template history or workplace meeting evidence into public history.
Keep old history and the private remote locally for provenance. Update the
website and HTML source excerpts to link the personal public repository.
Local secret state, dependencies and generated output remain excluded.
