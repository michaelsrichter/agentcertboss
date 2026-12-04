# Code tour: a generic signer and a hosted key owner

The private key starts inside the hosted agent process. The generic certificate
service sees a public signing request. This tour follows that boundary and
the two remote access checks.

Excerpts are extracted from current source during the web build. A missing or
ambiguous anchor fails the build. They contain no credentials or private
configuration. Clean builds link to the exact source commit; development
excerpts describe the working tree, not a released commit.

**Terms:** An application programming interface (API) accepts software
requests. A certificate authority (CA) signs public certificates. A certificate
signing request (CSR) carries a public key. A Personal Information Exchange
(PFX) bundle holds a certificate and private key. Transport Layer Security
(TLS) protects a connection; mutual TLS (mTLS) checks certificates on both
sides. A managed identity is an Azure-managed software sign-in.

## 1. Two projects and two websites

The green `frontend/src` console builds only into
`backend/AgentCertBoss.Api/wwwroot`. It lists generic owners, accepts pasted
CSRs, downloads public certificates, and revokes public records.

The purple-and-amber `frontend/agent` website builds only into
`backend/CertificateAgent/wwwroot`. The second .NET project runs in separate
modes: portal proxy, Foundry-hosted agent process, and remote target API.
These are separate hosts, not local tabs. The target API uses its own App
Service address so the hosted workload makes a real network mTLS call.

These are the only two production `.csproj` projects. The agent project has
three deployment roles. Both new App Service sites reuse the existing B1
plan; the target is `app-certagent-target-xdpj7n`.

Both websites publish these canonical docs with their own header, footer,
theme controls, and the same build stamp.

At the recorded build checkpoint, the runtime, portal, and target compiled.
The new backend passed 13 tests with 88.53% line coverage. These are build
and test results, not proof of deployed hosting, a remote TLS handshake, or
cloud ingestion.

### Recorded live verification: 3 December 2026

The live checks used Foundry `certificate-agent:3`, hosting mode
`foundry-hosted-agent-framework`, and `practiceModel=false`. The hosted process
enrolled its CSR, registered the public certificate on the user-owned
blueprint, and freshly verified access. These identify the captured deployment;
future versions must be read from status and the build stamp.

This sequence verifies issuance, replacement, and rejection of the retired key.

| Step | Certificate | Observed result | Run trace ID |
|---|---|---|---|
| Hosted enrollment, registration, and fresh verification, then both flows | `cert_3143b92cbbea4879b4373341445b6e41` | Flow A 200; network mTLS Flow B 200 | `77f7c9cfb8cf6c3eb66212e283edc057` |
| Rotation | `cert_b68c17c77d9745e6b6d9f51d48c68c33` | Replacement registered and freshly verified; first certificate then retired | Separate lifecycle checks; no invented run trace |
| Retired first key, tested again | `cert_3143b92cbbea4879b4373341445b6e41` | Fresh token request 401; mTLS 403 | `10f4faaa10b109115b021c906e3afd4e` |
| Live browser check of replacement | `cert_b68c17c77d9745e6b6d9f51d48c68c33` | Both flows 200 | `5f1dec413b95dc2e9cdf191b51c1ab54` |

The exact decoded Azure Monitor link queries each returned one stored flow
span. The browser's two per-flow link addresses and whole-run link matched the
actual returned URLs. Twelve desktop/320-pixel, light/dark screenshots showed
no overflow or script errors. See [stored-span evidence](telemetry/events.md#recorded-live-evidence-3-december-2026).

## 2. Foundry invokes the hosted application

The official invocation server receives commands in the Foundry process.
The root `azure.yaml` describes hosted .NET 10 code with Invocations 2.0,
not a prompt-agent definition. The portal forwards commands; it does not
load the key or quietly execute the tool itself.

```source-snippet
{"file":"backend/CertificateAgent/Program.cs","anchor":"// Foundry invokes this endpoint","lines":12}
```

`AgentWorkload.ExecuteAsync` handles status, enrollment, registration,
verification, renewal, retirement, and runs. Key operations happen inside
this workload, not inside the generic CA. It reads and saves protected
credential state across HTTP commands. It does not create a new local CA.

```source-snippet
{"file":"backend/CertificateAgent/AgentWorkload.cs","anchor":"public async Task<object> ExecuteAsync(","lines":16}
```

A reported blocked or not-deployed state leaves run controls off. A model
deployment, website, or agent version alone is not hosting proof.

`FrameworkReasoner` creates the Agent Framework agent and its approved C#
tool inside that hosted process. The tool's closure fixes the chosen asset,
flow, and certificate; the model cannot replace them.
`.AsAIAgent` creates the agent and `.RunAsync` executes it. The exact compiled
package versions are listed in the [API inventory](api/authentication-stack.md#compiled-runtime-and-package-versions).

```source-snippet
{"file":"backend/CertificateAgent/FrameworkReasoner.cs","anchor":"public async Task<string> RunAsync(","lines":16}
```

## 3. Only a public CSR crosses the CA boundary

The hosted workload generates an RSA key pair and signs a CSR. `PkiClient`
sends the signed public request, fixed generic policy, and generic owner.
The owner's name is `certificate-agent`, use case is `automation`, and
reference is `maintenance-workload`. Its SAN, a name carried in the certificate,
is `urn:demo:maintenance-workload`. No Entra fields go to the CA.

```source-snippet
{"file":"backend/CertificateAgent/PkiClient.cs","anchor":"public async Task<PublicCertificate> EnrollAsync(","lines":20}
```

The PKI client authenticates as the runtime's managed identity, with
`Certificates.Manage` for audience
`api://a49d52d8-9327-48a7-84c3-d6e837f6e491`. The separate target reads issuer
and inventory data using `Certificates.Read`. Neither borrows the visitor's
cookie or the selected workload certificate for PKI service access.

## 4. The generic service validates and signs

`CertificateService.EnrollAsync` checks generic enrollment policy. It stores a
public record with an owner, not an agent/blueprint mapping.

```source-snippet
{"file":"backend/AgentCertBoss.Api/CertificateService.cs","anchor":"public async Task<CertificateRecord> EnrollAsync(","lines":16}
```

`CertificateAuthority.CreateClientCertificate` validates the signed request,
subject, names, key size, dates, and client-authentication policy. It uses the
CA's own signing key. That key is different from the consumer's private key.

```source-snippet
{"file":"backend/AgentCertBoss.Api/CertificateAuthority.cs","anchor":"public X509Certificate2 CreateClientCertificate(","lines":16}
```

The service has no model, Graph, agent-registration, or maintenance dependency.
It returns the public certificate and issuer chain only.

## 5. The hosted owner protects the completed credential

The owner joins the returned public certificate to the private key it already
holds. `CredentialVault.SaveAsync` stores its state as a separate agent-owned
Key Vault secret. The PFX is password-protected and the secret is protected
at rest. The runtime identity controls access.

The hosted process cannot reach the old private vault. The new vault has a
public network endpoint with Entra role-based authorization for the exact
state secret. This is a documented private-network gap. A public endpoint
does not make the secret anonymous or place the key in session files.

```source-snippet
{"file":"backend/CertificateAgent/CredentialVault.cs","anchor":"public async Task SaveAsync(","lines":15}
```

The bundle does not go into a session filesystem: session files may be
API-readable. It is not part of the CA request, browser response, model tool
result, or named safe-logger input. This one-replica demo is not a distributed
key-management system.

After live verification, nine legacy runtime key/manifest files from the
combined app were removed from the CA runtime folder. Cleanup ran only after
a **DPAPI (Windows Data Protection API)**-protected backup and exact-file
hash/version guards. Those guards checked that the files had not changed
since inspection. No client private-key files remained in that runtime
folder afterward. The CA's own signing key was not a consumer key and was
not removed. This records the inspected folder's state; it does not claim
that every historical copy or protected backup was erased.

## 6. The chosen workload identity is not the platform credential

Foundry's platform-managed identity and generated blueprint credential have a
different job. Their private certificate is not available for this
client-certificate demonstration.

The demo explicitly assigns an existing user-owned workload blueprint and
its child Agent ID. The agent owner registers its own public certificate on
that chosen parent. The child has the maintenance role. This does not replace
or export Foundry's managed platform credentials.

The runtime's managed identity separately reaches the model, generic PKI API,
Key Vault, Graph, and logs. Directory-management permission is an explicit
deployment grant, not permission created by the model or website.

## 7. Flow A requests T1, then the child's T2

The private key signs a short-lived parent assertion. `BlueprintTokenAsync`
requests T1 and identifies the chosen child through `fmi_path`.

```source-snippet
{"file":"backend/CertificateAgent/AgentCertificateClient.cs","anchor":"private Task<string> BlueprintTokenAsync(","lines":16}
```

`AgentTokenAsync` exchanges T1 for child access token T2. The token is intended
for the remote maintenance API, not the model or Graph.

```source-snippet
{"file":"backend/CertificateAgent/AgentCertificateClient.cs","anchor":"public async Task<string> AgentTokenAsync(","lines":14}
```

The target validates issuer, signature, audience, expiry, allowed child
identity, and `Maintenance.Execute`. A certificate name or owner label grants
none of those permissions.

## 8. Flow B checks the same key over a real network connection

`CertificateTransport.cs` adds the selected certificate to
`HttpClientHandler.ClientCertificates`, which performs the actual remote TLS
handshake. It keeps normal server-certificate and hostname checks enabled
and disables redirects. This is not a manually supplied certificate header.

This current-source excerpt anchors the actual `CertificateTransport.CallAsync`
method. The private key is used by the HTTP handler during the network
handshake, not copied into a request body.

```source-snippet
{"file":"backend/CertificateAgent/CertificateTransport.cs","anchor":"public async Task<(int Status, string Body)> CallAsync(","lines":12}
```

The hosted workload presents that certificate to the separate target
host. The browser only talks to the portal and sees no client-certificate
prompt. The target App Service terminates
TLS and forwards the client certificate; the application does not treat an
arbitrary public header as a completed handshake.

`MaintenanceApi` maps the target routes and checks the public issuer chain,
valid dates, active generic inventory, and its own verified identity mapping.
The mapping belongs to the target, not the CA.

```source-snippet
{"file":"backend/CertificateAgent/MaintenanceApi.cs","anchor":"public static void Map(","lines":16}
```

This is not a loopback call inside the certificate-service host.

The live negative check sent a public `X-ARR-ClientCert` header without a
TLS private-key proof. The target returned HTTP 401. A copied public header
did not replace the required certificate handshake in that tested path.

## 9. Return evidence, not secrets

The approved tool runs only the selected flow: `both`, `token`, or `mtls`.
A skipped flow is null. A failed TLS connection can return status zero,
meaning no HTTP response, not “HTTP 0.”

The browser renders tool evidence separately from the model-written answer.
It never turns prose into an allowed result. Expired credentials are not
default selections, but can be deliberately selected for denial checks.

## 10. Follow each flow into Azure Monitor

OpenTelemetry supplies a trace ID for the run and a span ID for each access
check. A span is one step in a trace. The safe logger accepts fixed event
names, result numbers, and timings, not prompts or credentials.

The named logger uses `CertificateAgent.SafeRequests`, with
`service.name` set to `certificate-agent-runtime`. Its input and custom tags
are allowlisted. The app does not configure broad HTTP/body or general
`ILogger` export. That is not a claim that Azure stores only these custom
rows: the live browser trace also contained a standard SDK tool-metadata span.

The canonical `MonitorReader` query selects the new service and approved
`demo.event` values, excluding historical monolith traces and the extra
SDK span without `demo.event`. It returned three approved rows from the
browser trace's four stored spans.

```source-snippet
{"file":"backend/CertificateAgent/RequestTelemetry.cs","anchor":"activity?.SetTag(\"demo.event\", step);","lines":10}
```

`TraceLinks.AzureMonitor` validates the configured workspace and actual trace
identifiers, then builds an Azure Monitor query link. The frontend displays
only returned IDs and links. It does not fabricate them.

```source-snippet
{"file":"backend/CertificateAgent/TraceLinks.cs","anchor":"public static string AzureMonitor(","lines":16}
```

Flow A and Flow B have separately labeled links. Azure sign-in and workspace
read permissions are required. Allow time for ingestion and inspect matching
rows: a trace ID alone does not prove Azure stored the trace.

Per-flow links filter raw `Id` against the returned 16-character span ID.
The exact decoded queries were executed live for trace
`77f7c9cfb8cf6c3eb66212e283edc057`: Flow A matched
`b8f5f48268471ff3` and Flow B matched `36fce4a967635585`, one stored row each.
Rerun this check after SDK or link-format changes rather than assuming it
will always match.

The separate [request-log view](/monitor) reads a fixed safe projection.
Cloud-row `time` is the span start; local prepared-event time is completion.
Its local prepared rows are not cloud proof.

The complete browser trace's four rows were also searched using `pack_all()`,
which includes every stored column in those rows. The made-up credential
marker and caller trace marker beginning `111...` each had zero matches.
The extra SDK row had tool metadata, not one of the custom `demo.event`
values. This is bounded evidence for that stored trace, not a universal
privacy claim about every SDK or platform record. See the
[event list and metadata details](telemetry/events.md) and
[API inventory](api/authentication-stack.md).
