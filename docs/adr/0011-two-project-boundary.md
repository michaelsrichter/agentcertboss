# ADR 0011: Separate the certificate service from its hosted consumer

- Status: accepted; replaces the combined-application boundary in ADR 0010 and the prompt-agent execution shape in ADR 0009.
- Date: 2026-12-03
- Context: The combined application mixed public certificate issuance with an agent's private-key ownership and directory registration. A model call from a website did not prove that the agent's .NET process was hosted in Foundry. Two local routes also looked like separate products without providing a real service boundary.
- Decision: Keep Agent Cert Boss as a generic CSR-based certificate lifecycle service with a green website. Put the Microsoft Agent Framework workload, its private key, protected storage, Entra parent/child mapping, and two remote access flows in a second .NET project, with a separate purple-and-amber website and host.
- Consequences:
  - The CA knows generic owners and policy, not Foundry, agent identities, Graph, or maintenance tools.
  - The hosted owner creates the key. Only its public signing request goes to the CA; only a public certificate comes back.
  - Token and network mutual-TLS flows use the same selected key but return independent evidence and Azure Monitor trace links.
  - The two hosts share a configured website password, not cookies or workload credentials.
  - There are two production projects. The agent project has three deployment roles: Foundry runtime, portal App Service, and separate target App Service. Both new sites reuse the existing B1 plan.
  - The hosted server, not the browser, presents the client certificate to the remote target. Visitors see no client-certificate selection prompt.
  - The hosted owner stores protected PFX state in one exact Key Vault secret. The new vault uses a public network endpoint and Entra role-based authorization because hosting cannot reach the old private vault. The missing private path is a documented network gap.
  - Hosted deployment, network reachability, client-certificate forwarding, storage access, and telemetry need separate verification.
  - The UI reports active, blocked, or not deployed. It never substitutes a local process or old run for hosted proof.

A **CSR** is a certificate signing request carrying a public key. A **CA** is
the authority that signs it. **Mutual TLS** is a secure connection where both
sides prove certificate ownership. See the [architecture overview](../architecture/overview.md).
