# Architecture and trust maps

These maps show where the demo runs, where its keys stay, and how each
request is checked. A successful model answer is not proof of access.

**Terms used in the maps:**

- An **application programming interface (API)** handles software requests.
  The **user interface (UI)** is the website visitors use.
- **Microsoft Foundry** hosts the agent's model and instructions.
  **Microsoft Graph** manages directory records. A **tenant** is an
  organization directory. A **managed identity** is an Azure-managed identity
  used by the server, not the child agent.
- A **certificate authority (CA)** signs certificates. A **Personal Information
  Exchange (PFX)** file bundles a certificate with its private key.
  A **hardware security module (HSM)** protects keys in dedicated hardware.
- **Transport Layer Security (TLS)** protects a connection. **Mutual TLS
  (mTLS)** checks certificates on both sides. **HTTPS** is web traffic protected
  by TLS. **Loopback** means the connection stays inside the server.
- **Domain Name System (DNS)** finds a service's network address. **UTC** is
  Coordinated Universal Time, used for the monthly usage count.
- A **bearer token** is a signed proof presented by a caller.
  **PATCH** updates a service record. An **ETag** marks a record version so
  an update can check whether someone else changed it.

**Personal deployment, 29 October 2026:** a real Foundry prompt agent uses
a certificate registered on its real Entra Agent ID blueprint. Its bounded
tool reached both the token-protected API and the real loopback mTLS API
with HTTP 200. Automatic Graph replacement, overlap and old-key removal were
also verified; the old key then returned token-endpoint 401 and mTLS 403.
The hosting identity's explicit credential-only permission is tenant-wide.
See [evidence and limits](../operations/known-issues.md).

## Read the maps

Blue means hosting, purple means directory identity, green means private-key
or certificate checks, and gold means an important limit or operator step.
Arrows show step order, not a claim that two services share a network.
Each map has a numbered text alternative and a full-size SVG link. On a
phone, scroll inside the diagram. All diagrams are generated locally.

## 1. Deployment and trust boundaries

The website is publicly reachable behind one shared password. Its private
vault is reached over a virtual network (VNet), Private Link and private DNS.
The website visitor, App Service managed identity and child Agent ID have
different jobs. The visitor uses the page. The hosting identity calls Foundry
and manages credentials. The child identity asks to use the maintenance API.

```certboss-diagram
{
  "title": "Deployment: public website, private vault, real Foundry agent",
  "summary": "All demo Azure resources are in rg-certboss-personal-web in the personal credit subscription. Hosting is Central US; the dedicated Foundry account is East US 2.",
  "columns": [
    {"title":"Central US: one Linux B1 worker","steps":[
      {"kind":"host","boundary":"PUBLIC INTERNET / VISITOR SESSION","title":"Browser visits HTTPS website","lines":["Shared password creates a secure cookie.","No visitor Microsoft account is needed.","Management and docs require the cookie."],"next":"Protected website"},
      {"kind":"host","boundary":"PERSONAL SUBSCRIPTION / SEPARATE TENANT","title":"App Service runs .NET 10","lines":["app-certboss-personal-xdpj7n","UI, APIs, tool runtime and HTML docs.","One worker; no automatic scale-out."],"next":"Host-owned state"},
      {"kind":"private","boundary":"PERSISTENT /home/data/certboss","title":"Protect keys and public records","lines":["CA and Foundry PFX survive restart.","PFX contains an encrypted private key.","Scripted-lab keys are memory-only."]}
    ]},
    {"title":"Private vault and dedicated Foundry","steps":[
      {"kind":"private","boundary":"PRIVATE OUTBOUND VAULT ACCESS","title":"Managed identity reads passwords","lines":["VNet integration and private DNS.","One private endpoint to Key Vault.","Public vault data access is disabled."],"next":"Separate AI service"},
      {"kind":"host","boundary":"EAST US 2 / PAY-PER-TOKEN","title":"certboss-personal-foundry","lines":["Project: certboss; GPT-4.1 mini.","agentcertboss-maintenance-agent:1","Managed identity invokes Foundry."],"next":"Bounded function call"},
      {"kind":"warning","boundary":"COST AND EXECUTION BOUNDARY","title":"Host executes only the approved tool","lines":["Model receives no keys or tokens.","1,000 model attempts per UTC month.","Budget USD 40 alerts; not a hard cap."]}
    ]}
  ]
}
```

Private Link does not move Key Vault inside the VNet. The Foundry endpoint
is public and separately authenticated. The public App Service TLS edge is
not an external-agent mTLS gateway; the demonstrated mTLS happens on loopback.

## 2. Associate a certificate with an agent

A certificate signing request (CSR) carries a public key and requested names,
not the private key. The public certificate belongs on the **parent blueprint**,
not the child service principal, the directory record for the agent.
Writing an agent name in local data does not prove ownership or grant API access.

```certboss-diagram
{
  "title": "Certificate association: private key, blueprint, child Agent ID",
  "summary": "Graph read-back confirmed the issued public certificate and the specialized blueprint and child Agent ID types. A live child-token API call verified the association.",
  "columns": [
    {"title":"Runtime-owned certificate","steps":[
      {"kind":"private","boundary":"RUNTIME / PRIVATE KEY NEVER SENT","title":"Generate key pair and CSR","lines":["RSA private key stays in the runtime.","CSR includes the real agent identity.","Browser and model never receive the key."],"next":"Public signing request"},
      {"kind":"private","boundary":"DEMONSTRATION CERTIFICATE AUTHORITY","title":"Validate and sign the public key","lines":["CA checks the CSR and required fields.","Inventory stores association and status.","Not an enterprise or HSM-backed CA."],"next":"Encrypted key custody"},
      {"kind":"private","boundary":"SERVER-ONLY ENCRYPTED PFX","title":"Persist certificate with its key","lines":["Password is resolved from Key Vault.","Manifest records public key ID and state.","A local record is not a Graph receipt."]}
    ]},
    {"title":"Directory association","steps":[
      {"kind":"identity","boundary":"AUTHORIZED BLUEPRINT OWNER","title":"Register the public certificate","lines":["Only public certificate bytes reach Graph.","Read back key ID and exact public bytes.","No corporate credentials are reused."],"next":"Distinct child identity"},
      {"kind":"identity","boundary":"SPECIALIZED ENTRA AGENT ID OBJECTS","title":"Blueprint and child are different","lines":["Blueprint authenticates key ownership.","Child identifies the downstream caller.","Child has Maintenance.Execute API role."],"next":"Live acceptance check"},
      {"kind":"host","boundary":"VERIFIED / ACTUAL PROTECTED API","title":"Require a successful token/API check","lines":["Entra accepts the certificate assertion.","API accepts the exact child and role.","Only then allow Foundry-linked mTLS."]}
    ]}
  ]
}
```

The corporate FDPO tenant rejected the earlier demo CA. The separately
authorized personal tenant accepts this fresh certificate without changing
corporate policy. [Historical policy evidence](../operations/known-issues.md)
remains documented.

## 3. Two ways to authenticate

Authentication proves who is calling; authorization decides what that caller
may do. An assertion is a short-lived signed statement. T1 and T2 below are
actual Entra tokens; the browser and model never see them.

```certboss-diagram
{
  "title": "Verified token authentication and real mutual TLS",
  "summary": "The same runtime-owned certificate produced a successful child-token maintenance API call and a separate real TLS client-certificate call. Both returned HTTP 200.",
  "columns": [
    {"title":"Pattern A: certificate to Entra tokens","steps":[
      {"kind":"private","boundary":"RUNTIME / CERTIFICATE PRIVATE KEY","title":"Sign a client assertion","lines":["Issuer and subject identify the blueprint.","Audience is the tenant token endpoint.","Unique ID and short expiry limit replay."],"next":"First token exchange"},
      {"kind":"identity","boundary":"ENTRA TOKEN SERVICE / T1","title":"Authenticate the parent blueprint","lines":["Scope: AzureADTokenExchange/.default.","fmi_path names the real child Agent ID.","Entra checks the registered public key."],"next":"Second token exchange"},
      {"kind":"identity","boundary":"ENTRA TOKEN SERVICE / T2","title":"Obtain the child API token","lines":["Use T1 as the child's assertion.","Scope names the maintenance API audience.","T2 identifies the permitted child caller."],"next":"API authorization"},
      {"kind":"host","boundary":"PROTECTED /maintenance/actions","title":"Validate token and permission","lines":["Check signature, issuer, audience, expiry.","Require role and exact child identity.","Only this route can skip the visitor cookie."]}
    ]},
    {"title":"Pattern B: direct certificate authentication","steps":[
      {"kind":"private","boundary":"SAME RUNTIME-OWNED CERTIFICATE","title":"Select its persisted private key","lines":["No token is needed on this path.","Metadata cannot impersonate ownership.","Registration must already be verified."],"next":"Real TLS handshake"},
      {"kind":"private","boundary":"LOOPBACK HTTPS / PORT 8443","title":"Present the client certificate","lines":["Runtime proves private-key possession.","Client verifies the server certificate too.","No TLS validation bypass is used."],"next":"Per-request checks"},
      {"kind":"private","boundary":"MAINTENANCE API / LOCAL POLICY","title":"Validate certificate and active record","lines":["Check chain, dates, thumbprint and mapping.","Retired inventory records are denied.","Prompt text cannot override this check."],"next":"Safe result"},
      {"kind":"host","boundary":"TOOL RESULT / THEN MODEL ANSWER","title":"Show distinct evidence for both paths","lines":["Actual HTTP status and stage are shown.","Only safe results go back to Foundry.","Maintenance data is synthetic."]}
    ]}
  ]
}
```

The token API rejects the wrong role, audience or identity. The mTLS API
rejects an unknown or inactive certificate. The local certificate check
does not independently query Graph: registration is established separately
by the live certificate-token verification.

## 4. Rotation, retirement and token lifetime

Rotation creates a replacement before the old certificate expires. Overlap
lets callers switch without removing the only working key. Local retirement
and directory key removal are separate operations.

```certboss-diagram
{
  "title": "Lifecycle: verified automatic credential cutover",
  "summary": "Automatic credential-only PATCH registration and removal passed with the managed identity. Fresh certificate-token acquisition is a runtime precondition, not Graph authorization. The directory permission is tenant-wide.",
  "columns": [
    {
      "title": "Replacement and overlap",
      "steps": [
        {
          "kind": "private",
          "boundary": "RUNTIME / NEW PRIVATE KEY",
          "title": "Issue a distinct replacement",
          "lines": [
            "Keep both certificate records.",
            "Do not overwrite the working credential.",
            "Persist pending-registration on failure."
          ],
          "next": "Directory registration"
        },
        {
          "kind": "identity",
          "boundary": "HOST IDENTITY / CREDENTIAL-ONLY GRAPH",
          "title": "Register exact pending public key",
          "lines": [
            "Fresh certificate exchange checks signer.",
            "PATCH preserves and reads back every key.",
            "Credential-only permission is tenant-wide."
          ],
          "next": "Verify before switching"
        },
        {
          "kind": "host",
          "boundary": "LIVE TOKEN API AND mTLS",
          "title": "Verify the replacement",
          "lines": [
            "New child-token API call returns 200.",
            "New real mTLS call returns 200.",
            "Only then retire the old credential."
          ]
        }
      ]
    },
    {
      "title": "Retirement and honest state",
      "steps": [
        {
          "kind": "private",
          "boundary": "INVENTORY / NEXT mTLS REQUEST",
          "title": "Retire the old local record",
          "lines": [
            "Require a verified active replacement.",
            "Old mTLS is denied immediately.",
            "Graph failure records removal-pending."
          ],
          "next": "Automatic Graph reconciliation"
        },
        {
          "kind": "identity",
          "boundary": "MANAGED IDENTITY / GRAPH READ-BACK",
          "title": "Remove only the retired public key",
          "lines": [
            "Use the verified replacement certificate.",
            "Preserve and read back remaining public keys.",
            "Old fresh-token request then returns 401."
          ],
          "next": "Token lifetime caveat"
        },
        {
          "kind": "warning",
          "boundary": "ALREADY-ISSUED ACCESS TOKENS",
          "title": "Removal does not erase existing T2",
          "lines": [
            "Previously issued tokens may still work.",
            "Fresh-token denial is tested separately.",
            "Runtime pending state is not a Graph receipt."
          ]
        }
      ]
    }
  ]
}
```

After each update, the runtime reads Graph again to check the public keys.
It may repeat reads briefly while the identity servers catch up. It never
repeats an uncertain write blindly. Without an ETag, it cannot protect an update
against edits from another controller. Run only one controller and do not edit
keys in the portal during an update. A production system needs a separate way
to stop already-issued bearer tokens at once.

## More detail

- [Foundry and Agent ID benefits](foundry-benefits.md)
- [Code tour](../code-tour.md)
- [Authentication controls](../security/auth.md)
- [Running costs](../cost/README.md)
- [Microsoft Entra Agent ID](https://learn.microsoft.com/entra/agent-id/)
- [Microsoft Foundry](https://learn.microsoft.com/azure/ai-foundry/)
- [Blueprint credential permissions](https://learn.microsoft.com/graph/api/agentidentityblueprint-addkey?view=graph-rest-beta)
