# Architecture sequence

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant Foundry as Microsoft Foundry Agent Service
    participant Auth as Certificate Automation / Runtime Auth
    participant Vault as Key Vault or secure local PFX
    participant Entra as Microsoft Entra Agent ID
    participant AgentCertBoss as Mock AgentCertBoss CM API
    participant Graph as Microsoft Graph
    participant API as Protected Demo API / MCP Server

    Note over Foundry,Entra: Provisioning
    Foundry->>Entra: Create agent identity blueprint and agent identity
    Entra-->>Foundry: agentIdentityBlueprintId + agentIdentityId

    Note over Auth,Graph: API-driven certificate bootstrap
    Auth->>Vault: Generate or load private key and create CSR
    Auth->>AgentCertBoss: POST /v1/certificates/enroll/csr with agent metadata
    AgentCertBoss-->>Auth: Signed certificate, thumbprint, certId, expiry
    Auth->>Graph: Register public cert on blueprint keyCredentials
    Graph-->>Auth: Certificate credential registered
    Auth->>Entra: Assign API app role / permission to agent identity

    Note over User,API: Runtime calls with two certificate auth patterns
    User->>Foundry: Ask agent to perform protected maintenance check
    alt Pattern A - Certificate assertion to Entra token
        Foundry->>Auth: Request token for protected API audience
        Auth->>Vault: Sign client assertion with private key
        Auth->>Entra: Blueprint authenticates with certificate assertion
        Entra-->>Auth: Token-exchange token for agent identity
        Auth->>Entra: Exchange for API token scoped to protected API audience
        Entra-->>Auth: Access token for agent identity
        Auth-->>Foundry: Access token for protected API
        Foundry->>API: Call protected endpoint with Entra token
        API->>Entra: Validate issuer, audience, signature, roles and agent identity
        API-->>Foundry: Authorized maintenance data and action result
    else Pattern B - Direct mTLS certificate authentication
        Foundry->>Auth: Request direct mTLS call to protected API
        Auth->>Vault: Load same blueprint-linked client cert and prove key possession
        Auth->>API: Open TLS connection with client certificate
        API->>AgentCertBoss: Check cert status from CRL OCSP or inventory cache
        AgentCertBoss-->>API: Certificate active
        Auth->>API: Call protected endpoint over mTLS channel
        API-->>Auth: Authorized maintenance data and action result
        Auth-->>Foundry: mTLS call result
    end
    Foundry-->>User: Agent summarizes result and authentication mode used

    Note over AgentCertBoss,Graph: Rotation
    AgentCertBoss->>Auth: Expiry/rotation event
    Auth->>Vault: Generate replacement key/CSR
    Auth->>AgentCertBoss: Renew certificate by API
    AgentCertBoss-->>Auth: Replacement certificate
    Auth->>Graph: Add new certificate and remove old blueprint certificate
    Auth->>API: Update mTLS allow list or trust cache if pinned by thumbprint
    Auth->>AgentCertBoss: Mark old cert retired/revoked in inventory
```
