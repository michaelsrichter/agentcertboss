# API and authentication inventory

The certificate API signs public requests. The agent API owns the key,
directory registration, and access tests. They are separate services with
independent websites.

An **application programming interface (API)** accepts software requests.
A **software development kit (SDK)** is a library that helps call one.
A **certificate authority (CA)** signs public certificates. A **certificate
signing request (CSR)** carries a public key. **Microsoft Graph** manages
directory records. **Transport Layer Security (TLS)** protects a connection;
**mutual TLS (mTLS)** checks certificates on both sides.

## Compiled runtime and package versions

There are two production `.csproj` projects. The agent project targets .NET
10 and uses these compiled **NuGet packages**, downloadable .NET libraries.
Package compilation is build evidence. Separate live verification on
3 December 2026 also passed hosted enrollment, registration, both access
flows, rotation, and retired-key denial. The captured deployment was
`certificate-agent:3`, with `hostingMode=foundry-hosted-agent-framework` and
`practiceModel=false`; the version is not a permanent “latest” setting.

| Package | Compiled version | Job |
|---|---|---|
| `Microsoft.Agents.AI.Foundry` | `1.24.0-preview.261006.1` | Agent Framework agent creation and execution through `.AsAIAgent` and `.RunAsync` |
| `Azure.AI.AgentServer.Invocations` | `1.0.0-beta.7` | Official hosted invocation server |
| `Azure.Monitor.OpenTelemetry.Exporter` | `1.7.0` | Safe trace export to Azure Monitor |

The configured Microsoft package mirror does not offer Invocations beta 8.
The Agent Framework 1.28 trial produced a dependency mismatch in this
environment. These versions record the set that actually compiled; they do
not claim later releases are generally unsupported. Retest the complete
dependency set before changing a preview version.

The root `azure.yaml` describes **hosted code**, with the .NET 10 runtime and
Invocations `2.0.0` protocol. It does not create a prompt-agent definition.
The protocol version is separate from the invocation-server package version.

## Generic certificate service: Agent Cert Boss

The green console and generic API run in `backend/AgentCertBoss.Api`.
Owner labels support services, devices, and automation equally. They contain
no Foundry, parent-blueprint, or child-Agent-ID fields.

These are the certificate routes. “Public” describes certificate material,
not anonymous management permission. The website gate and machine authorization
remain separate from certificate policy.

The PKI API's application ID URI, the audience expected in machine tokens, is
`api://a49d52d8-9327-48a7-84c3-d6e837f6e491`.
The hosted runtime uses `Certificates.Manage` for lifecycle work.
The remote target uses `Certificates.Read` for issuer and inventory checks.
Read access must not grant enrollment, renewal, or revocation.

| Method and route | Input or result |
|---|---|
| `GET /v1/issuer` | Public `certificatePem` and supported `policies` |
| `GET /v1/certificates` | Public records; optional `ownerReference`, `useCase`, and `status` filters |
| `GET /v1/certificates/{id}` | One public certificate record |
| `POST /v1/certificates/enroll/csr` | Signed public CSR, subject, SAN names, generic owner, policy, allowed metadata |
| `POST /v1/certificates/{id}/download` | Public certificate output; no private key |
| `POST /v1/certificates/{id}/renew` | Replacement CSR and names; old key stays with its owner |
| `POST /v1/certificates/{id}/revoke` | Supported reason; updates public lifecycle state |
| `GET /v1/events` | Website lifecycle events |
| `GET /v1/certificates/events` | Lifecycle events for authorized machine clients |
| `GET /health` | Process/dependency state; no certificate creation or model call |

A record contains `certificateId`, `status`, `subject`, `issuer`,
`thumbprintSha256`, `certificatePem`, `chainPem`, `notBefore`, `notAfter`,
`owner: {name,useCase,reference}`, and `metadata`.

Events contain `timestamp`, `eventType`, `certificateId`, `ownerReference`,
and `detail`. A subject alternative name (**SAN**) is a name carried inside
the certificate; it is not an application permission.

### Example enrollment body

The browser accepts a pasted CSR. It never uploads a private key.

```json
{
  "csrBase64": "<base64 of signed PKCS#10 public request>",
  "subject": "CN=stock-service-01",
  "san": ["URI:urn:demo:stock-service-01"],
  "owner": {
    "name": "Stock service",
    "useCase": "service",
    "reference": "stock-service-01"
  },
  "policy": {
    "template": "ClientAuthentication",
    "keyType": "RSA",
    "keyLength": 2048,
    "validityDays": 30,
    "exportablePrivateKey": false
  },
  "metadata": {"environment": "azure-demo"}
}
```

The service validates the signed CSR and policy. It cannot attach or export
the consumer key because it never receives it. There are no `/demo`,
`/foundry`, agent-management, or maintenance routes in this project.

## Agent application: Certificate Agent Lab

The second .NET project, `backend/CertificateAgent`, has separate deployment
modes for its portal, Foundry-hosted process, and remote target API. These are
three deployment roles of one project, not three production projects. The purple
portal uses these same-origin management routes. It never calls a local PKI
agent route.

The portal and target reuse the existing B1 App Service plan. The target host,
`app-certagent-target-xdpj7n`, receives the hosted process's real mTLS connection.
The browser stays on the purple portal and gets no client-certificate prompt.

| Method and route | Meaning |
|---|---|
| `GET /v1/agent/status` | Report hosting, chosen workload identity, monthly attempts, and public credential state |
| `POST /v1/agent/enroll` | Create key and CSR inside the hosted process; return a pending public credential |
| `POST /v1/agent/{id}/register` | Register that exact public certificate on the chosen parent blueprint |
| `POST /v1/agent/{id}/verify` | Obtain fresh child-token access and verify target acceptance |
| `POST /v1/agent/{id}/renew` | Create a replacement key/CSR; register and verify it before retiring the old one |
| `POST /v1/agent/{id}/retire` | Stop the old public record and target mapping; remove its parent credential |
| `POST /v1/agent/run` | Run the approved tool for `both`, `token`, or `mtls` |
| `GET /v1/monitor/status` | Logging setup, approved fields, and local prepared rows |
| `GET /v1/monitor/logs` | Fixed safe cloud query; no caller-written query |
| `GET /health` | Process state without paid model work |

Management POST bodies are `{}`. A run body is:

```json
{"certificateId":"<selected public ID>","assetId":"P-103","flow":"both"}
```

Status includes `enabled`, `hostingStatus: active|blocked|not-deployed`,
`hostingMode: foundry-hosted-agent-framework`, `projectEndpoint`, `agentName`,
`agentVersion`, `agentIdentityId`, `agentIdentityBlueprintId`, `pkiUrl`,
`monthlyCallLimit`, `monthlyCallAttempts`, and `credentials`.

Each credential has `certificateId`, `graphKeyId`, `registration`, and a nested
generic public `record`. An ID or pending state is not proof of registration.
The browser uses only a verified, active, in-date credential as the default.

### Run response and trace links

The response contains model `answer`, `tool`, `runtime`, and optional `usage`.
`runtime` names the hosting mode, agent, and version.

`tool` contains the selected certificate and chosen workload identity IDs.
Its `token` and `mtls` objects each contain the returned `statusCode`, `stage`,
`traceId`, `spanId`, and `azureMonitorUrl`. A skipped flow may be null.
`tool.monitoring` contains whole-run trace information.
`simulatedMaintenanceData` labels made-up maintenance content.

The frontend separates access evidence from model text. It shows
**Open Flow A in Azure Monitor** and **Open Flow B in Azure Monitor** only
when the step returns a trace ID and a safe Azure portal URL. It never creates
a successful result, trace ID, or portal query in the browser.

Status zero means no HTTP response. Missing evidence is not success.
Azure sign-in and workspace read permissions are required; cloud ingestion
can take minutes. A trace ID alone is not proof that Azure stored the record.

The recorded live run returned Flow A 200 and network mTLS Flow B 200 under
trace `77f7c9cfb8cf6c3eb66212e283edc057`. Executing the exact decoded link
queries selected Flow A span `b8f5f48268471ff3` and Flow B span
`36fce4a967635585`, one stored row each.

After replacement and retirement, the first key's fresh token request
returned 401 and mTLS returned 403 under trace
`10f4faaa10b109115b021c906e3afd4e`. A later browser check of the replacement
returned 200 for both flows under `5f1dec413b95dc2e9cdf191b51c1ab54`.
A forged public `X-ARR-ClientCert` header without TLS key possession was
also rejected by the target with 401.

## Three identities, not one

1. **Visitor:** the shared operator-provided website password opens each host
   independently. Host-only cookies are not workload credentials.
2. **Hosted platform identity:** `DefaultAzureCredential` uses the Azure-managed
   runtime identity for the model, PKI API, Key Vault, Graph, and logs.
   The platform-generated blueprint credential stays platform-managed.
3. **Chosen certificate workload:** the demo explicitly assigns an existing
   user-owned parent blueprint and child Agent ID. The owner registers its
   own public certificate there. That key proves T1/T2 and remote mTLS access.
   It does not replace or export Foundry's platform credentials.

The PKI machine API checks its configured audience and the relevant service
role: runtime `Certificates.Manage` or target `Certificates.Read`.
The maintenance token API checks the child token and `Maintenance.Execute`.
Neither accepts a website cookie in place of its workload proof.

## Libraries and remote interfaces

This table states what each integration proves and what it does not.

| Interface | Role and boundary |
|---|---|
| .NET `System.Security.Cryptography` and X.509 APIs | Hosted key/CSR creation; separate CA public-request signing and validation |
| .NET Microsoft Agent Framework in `FrameworkReasoner.cs` | `.AsAIAgent` creates the tool-enabled agent; `.RunAsync` executes it in the hosted process |
| Foundry Agent Service Invocations 2.0 | Portal forwards bounded commands to the configured .NET 10 hosted code, not a prompt-only proxy |
| `Azure.Identity.DefaultAzureCredential` | Platform access without an Azure password in code; not the certificate workload child |
| Key Vault secret API | Protected PFX state in one exact agent-owned secret; new public-network/Entra-RBAC vault; no session-file keys |
| Microsoft Graph blueprint credentials | Public-key registration, read-back, and removal owned by the agent app |
| Entra OAuth token endpoints | Certificate assertion to T1; child exchange to T2 for the maintenance API |
| Remote maintenance token endpoint | Checks Entra token signature, issuer, audience, dates, child, and role |
| `CertificateTransport.cs` and target App Service TLS endpoint | `HttpClientHandler.ClientCertificates` performs the real network handshake, followed by strict chain/inventory/mapping checks |
| Named safe request logger | `CertificateAgent.SafeRequests`, service `certificate-agent-runtime`; allowlisted input and three approved rows for a two-flow run |
| Hosted SDK/platform telemetry | The live complete trace also stored a standard tool-metadata span; it is outside the website's eight-field view and has no `demo.event` |
| Azure Monitor query link / Logs API | Direct per-flow portal investigation and fixed safe cloud read-back |

The mock CA is not an EJBCA SDK adapter. A future enterprise CA adapter must
preserve the public-CSR/private-owner boundary.

The hosted process cannot reach the old private vault. Its new Key Vault
uses a public endpoint with Entra role-based authorization. This is a
[private-network gap](../architecture/azure-services.md#network-and-operations-limits),
not anonymous secret access. The hosted deployment and live flow evidence
were verified on 3 December 2026; the private-network gap remains.

The canonical cloud-row query filters `AppRoleName` to
`certificate-agent-runtime` and approved `demo.event` values. It intentionally
returned three approved rows from the browser trace's four stored spans,
excluding historical monolith traces and the SDK-only tool span.
Per-flow portal links compare raw dependency `Id` to the returned 16-character
span ID. The exact live queries matched one stored span each. The browser's
per-flow and whole-run link addresses matched the returned URLs.

The app's safe logger does not accept credentials, prompts, or answers.
It does not configure broad HTTP/body or general application-log export.
The complete trace can still include SDK metadata, including tool name,
description, call ID, and content-tracking identifiers. The framework receives
no private key, bearer token, or certificate blob in its tool result.
Do not treat the eight-field website projection as an inventory of every
platform property. See the [full stored-trace check](../telemetry/events.md#recorded-live-evidence-3-december-2026).

Official references: [Agent Framework](https://learn.microsoft.com/agent-framework/),
[Foundry hosted agents](https://learn.microsoft.com/azure/ai-foundry/agents/concepts/hosted-agents),
[Entra Agent ID](https://learn.microsoft.com/entra/agent-id/),
[Graph](https://learn.microsoft.com/graph/overview),
[App Service client certificates](https://learn.microsoft.com/azure/app-service/app-service-web-configure-tls-mutual-auth),
and [Azure Monitor OpenTelemetry](https://learn.microsoft.com/azure/azure-monitor/app/opentelemetry-enable).
