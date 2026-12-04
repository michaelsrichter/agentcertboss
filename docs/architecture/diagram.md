# System map: two projects, one public certificate contract

The certificate service signs the public half. The hosted agent keeps the
private half and uses it for two independent network access checks.

This is a **design map**, not live run progress or proof of a deployed
Foundry container. The agent app reports hosting state separately. Returned
flow evidence and stored traces prove individual runs.

## Read the boundaries

An **application programming interface (API)** accepts software requests.
A **certificate authority (CA)** signs public certificates. A **certificate
signing request (CSR)** contains the public key for signing. **Transport Layer
Security (TLS)** protects a connection. **Mutual TLS (mTLS)** checks
certificates on both sides.

The diagram below is the single source for the generated image and its
numbered text alternative. Blue means hosting, purple means identity,
green means certificate checks, and gold means limits. Arrows show the design
sequence within each column; text names each network crossing.

```certboss-diagram
{
  "title": "Separate certificate service and hosted owner",
  "summary": "Only a public signing request crosses into the generic CA. The private key is created inside Foundry and used for both remote flows. Reported hosting state is not deployment proof.",
  "columns": [
    {
      "title": "Generic certificate service",
      "steps": [
        {"title":"Green certificate website","boundary":"APP SERVICE / PROJECT 1","kind":"host","lines":["Agent Cert Boss","Services, devices, automation","No agent or Graph integration"]},
        {"title":"Validate public signing request","boundary":"GENERIC CA BOUNDARY","kind":"private","lines":["Receive CSR over the network","Check subject, names, and policy","No consumer private key received"]},
        {"title":"Return signed public certificate","boundary":"PUBLIC DATA ONLY","kind":"private","lines":["Save public owner-based inventory","Record generic lifecycle events","Return certificate and issuer chain"]},
        {"title":"Revoke the public record","boundary":"CA RESPONSIBILITY","kind":"private","lines":["Owner requests lifecycle changes","Consumers check current inventory","No Entra credential management"]},
        {"title":"Mock enterprise integration","boundary":"DEMO LIMIT","kind":"warning","lines":["No live EJBCA product connected","No HSM, OCSP, or published CRL","Do not use with real equipment"]}
      ]
    },
    {
      "title": "Hosted certificate owner",
      "steps": [
        {"title":"Purple agent website forwards","boundary":"APP SERVICE / PROJECT 2","kind":"host","lines":["Certificate Agent Lab","Commands go to Foundry runtime","Separate host-only website cookie"]},
        {"title":"Create private key inside Foundry","boundary":"FOUNDRY / .NET AGENT FRAMEWORK","kind":"private","lines":["Hosted process creates key + CSR","Only CSR goes to generic CA","Public certificate comes back"]},
        {"title":"Protect key + public certificate","boundary":"AGENT-OWNED KEY VAULT SECRET","kind":"private","lines":["Password-protected PFX at rest","Never use API-readable session files","Public network + Entra authorization"]},
        {"title":"Register the public parent key","boundary":"CHOSEN WORKLOAD / ENTRA + GRAPH","kind":"identity","lines":["User-owned parent and child assigned","Platform credential stays separate","Agent app owns verified mapping"]},
        {"title":"Report actual hosting state","boundary":"PROOF IS SEPARATE FROM DESIGN","kind":"warning","lines":["Active, blocked, or not deployed","A configured model is not hosting","Only returned runs show flow evidence"]}
      ]
    },
    {
      "title": "Two remote access flows",
      "steps": [
        {"title":"Same selected private key","boundary":"HOSTED AGENT PROCESS","kind":"private","lines":["Approved tool runs selected flow","No model-controlled target or key","Synthetic pump P-103 only"]},
        {"title":"Flow A: T1 then child token T2","boundary":"ENTRA TOKEN ENDPOINTS","kind":"identity","lines":["Key signs parent assertion","Exchange includes child fmi_path","Remote API checks token + role"]},
        {"title":"Flow B: network mTLS handshake","boundary":"SEPARATE TARGET HOST / PROJECT 2","kind":"private","lines":["Same private key proves ownership","TLS edge forwards public certificate","Not a CA-host loopback connection"]},
        {"title":"Strict target checks","boundary":"MAINTENANCE API / PROJECT 2","kind":"private","lines":["Issuer chain and valid dates","Active public certificate inventory","Verified child-identity mapping"]},
        {"title":"Check each returned trace","boundary":"AZURE MONITOR / EVIDENCE","kind":"host","lines":["Flow A and B have separate links","Sign-in and workspace access needed","Trace ID alone is not stored proof"]}
      ]
    }
  ]
}
```

## What never crosses into the CA

The consumer private key, protected bundle password, Entra assertions, child
tokens, Graph authorization, and agent-to-identity mapping stay outside the
generic service. Its own CA signing key has a different purpose: signing
public certificates.

There are two production projects, but the agent project has three deployment
roles: Foundry runtime, purple portal App Service, and separate target App
Service. Both new sites reuse the existing B1 plan. The browser stays on the
portal; the hosted server makes the target's mTLS connection, without a
browser certificate prompt.

The Key Vault box does not claim private network connectivity. The hosted
process cannot reach the old private vault. Its new public-network vault uses
Entra role-based authorization and one exact state secret. This is a
[documented network gap](azure-services.md#network-and-operations-limits).
Live verification on 3 December 2026 passed hosted enrollment, registration,
fresh child-token access, and network mTLS. The exact per-flow Azure Monitor
queries each returned one stored span. See the
[recorded evidence](../telemetry/events.md#recorded-live-evidence-3-december-2026).
This diagram remains a design map, not a live progress display.

The complete browser trace included three custom request rows plus one SDK
tool-metadata span. The fixed website query intentionally returns the three
approved rows; the complete trace can contain additional platform metadata.

## Managed identity is not the workload certificate

Azure's **managed identity**, an Azure-managed software sign-in, reaches the
model, PKI API, protected storage, and logs. The selected workload certificate
separately proves maintenance access. Do not combine their permissions.

## Rotation is an owner workflow

The hosted owner creates a replacement key and CSR. It registers and verifies
the replacement before removing the old credential. The generic service only
issues and revokes public records. Tokens already issued can work until expiry.

This sequence passed live: after replacement and old-key retirement, a fresh
token request with the old key returned 401 and its mTLS call returned 403.
A later browser run with the replacement returned 200 for both flows.

Read the [data flow](data-flow.md), [source tour](../code-tour.md), and
[API contract](../api/authentication-stack.md) for precise checks.
