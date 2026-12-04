# Safe request rows and the complete stored trace

A **trace** links the steps of one request. A **span** records one step.
**OpenTelemetry** supplies trace and span identifiers. **Application Insights**
and its linked **Log Analytics workspace** store records that **Azure Monitor**
can query.

The website shows a small approved view of these records. It is not a list
of every property in the complete SDK or platform trace. A model answer or
local prepared event is not cloud-storage proof.

## Named safe request events

`backend/CertificateAgent/RequestTelemetry.cs` writes the custom source
`CertificateAgent.SafeRequests`, with `service.name=certificate-agent-runtime`.
Its inputs and tags are allowlisted: fixed result names, numeric outcomes,
timings, trace context, and release information.

These are the custom events selected by the website's fixed query.

| Event / span | Trigger | Approved information | Destination |
|---|---|---|---|
| `agent_request` / `invoke_agent` | A hosted run completes or fails | Trace ID, selected flow, duration, fixed outcome, release; status zero means no run-level HTTP result | Azure Monitor when enabled; bounded recent local rows |
| `access_check` / `certificate_flow` | A selected token or mTLS check finishes | Trace/span IDs, fixed flow, returned HTTP status or zero, duration, fixed outcome, release | Same safe request source |

`token` runs Flow A. `mtls` runs Flow B. `both` runs both.
The custom log's flow values are `entra_token`, `direct_mtls`, and `both`.
There is no fabricated access event for a skipped flow.

A two-flow run produces three approved request rows: one run summary and
two access checks. Each check has its own span ID and returned Azure Monitor
link. Status zero means **no HTTP response**, such as a TLS handshake failure,
not “HTTP 0.”

The website's eight fields are `time`, `traceId`, `step`, `flow`, `statusCode`,
`durationMs`, `outcome`, and `release`. These are a **projection**, a chosen
set of columns returned by a query. They do not limit every column or property
Azure stores.

Cloud-row `time` is the span's **start** time from `TimeGenerated`. A local
prepared event records when the step **finished**. Match trace and span
details rather than expecting those two timestamps to be identical.

These are the named logger's custom span attributes.

| Attribute | Allowed meaning |
|---|---|
| `demo.event` | `agent_request` or `access_check` |
| `demo.flow` | `both`, `entra_token`, or `direct_mtls` |
| `demo.status_code` | Actual numeric HTTP status; zero when no HTTP response applies |
| `demo.duration_ms` | Elapsed milliseconds, rounded by the logger |
| `demo.authz.outcome` | `allowed`, `denied`, `failed`, `no_http_response`, `request_failed`, or `access_failed` |
| `demo.release` | Approved source revision or `local` |

The safe source also sets `deployment.environment.name` and
`gen_ai.operation.name` (`invoke_agent` or `execute_tool`). Standard resource
fields include `service.name` and `service.version`. Trace/span IDs are
OpenTelemetry context, not model-generated fields.

```source-snippet
{"file":"backend/CertificateAgent/RequestTelemetry.cs","anchor":"private void Write(Activity? activity, ActivityTraceId traceId, string step, string flow,","lines":21}
```

## SDK and platform metadata is a separate boundary

The app's safe logger explicitly selects its custom source. It does not
configure broad HTTP/body or general `ILogger` application-log export.
That configuration is not proof that the hosted SDK/platform emits no other
spans.

The complete stored browser trace contained a standard SDK tool span for
`execute_tool`, named `Run_CheckMaintenance_0`. It had no `demo.event`, so the
fixed website query excluded it. Its additional metadata keys included:

- `gen_ai.tool.type`
- `gen_ai.tool.name`
- `gen_ai.tool.description`
- `gen_ai.tool.call.id`
- `_MS.GenAIContentId`

These are outside the website's eight-field view. A tool description is
descriptive text; a content-tracking identifier is SDK metadata. Neither
should be silently presented as one of the approved custom fields.
The presence of an SDK metadata row does not by itself prove what other
content is or is not recorded elsewhere.

## Credential boundaries and privacy limits

The **named logger** has no input for website passwords, private keys,
certificate blobs, PFX bundles, signed assertions, access tokens, request
headers/bodies, prompts, answers, raw exceptions, agent IDs, or blueprint IDs.
It accepts fixed result names and numbers instead of collecting rich content
and trying to remove secrets afterward.

The approved framework tool receives public outcomes and identifiers, not
the private key, bearer token, or certificate blob. Its tool output therefore
does not contain those credentials. This is a data-flow boundary, not a
universal promise about every future SDK, model, diagnostic source, or
platform audit record.

The safe request source starts a fresh context. It does not copy caller
trace state or baggage, extra caller-supplied context, into its custom rows.
Browser theme changes stay in local storage. The UI sends only the selected
certificate ID, made-up asset ID, and flow in the run request; it sends no
separate browser analytics event.

The complete-row check below tests a specific stored trace. It is broader
than reading eight columns, but it does not inspect every historical record
or every storage system.

## Direct links for both real flows

The evidence panel uses each returned `traceId`, `spanId`, and
`azureMonitorUrl`. Its labels are **Open Flow A in Azure Monitor** and
**Open Flow B in Azure Monitor**. Links open a new tab with
`rel="noopener noreferrer"`. Unsafe or absent URLs do not become links.
A skipped flow shows “Not run,” not a sample trace.

`TraceLinks.AzureMonitor` validates the configured workspace resource ID and
actual identifiers. It builds a fixed query for the trace and optional span,
then compresses and encodes the query for Azure's shared-query blade.
The browser and model do not invent that query.

The per-flow query compares raw dependency `Id` to the returned 16-character
span ID. The exact decoded link queries were executed live and each selected
one stored span, as recorded below. The whole-run link filters by
`OperationId` without the span filter. Recheck matching after SDK or link
format changes.

Opening a link requires Azure sign-in and workspace permissions, such as
Log Analytics Reader. Cloud ingestion can take minutes. A new trace ID or
valid-looking URL alone is still not storage proof.

## Fixed cloud read-back

The agent portal exposes `/v1/monitor/status` and `/v1/monitor/logs`.
Status lists the named logger's approved/excluded inputs and labels local
prepared rows as **not ingestion proof**.

The reader queries the latest 50 approved rows from the last 24 hours.
Its canonical filter is `AppRoleName == "certificate-agent-runtime"`, followed
by the two approved `demo.event` values. Historical monolith traces and the
standard SDK row without `demo.event` are intentionally excluded.
Callers cannot submit their own query. The server validates returned fields
and caches results briefly. The browser receives no Azure query token.

```source-snippet
{"file":"backend/CertificateAgent/MonitorReader.cs","anchor":"public const string Query =","lines":12}
```

The runtime's managed identity, an Azure-managed software sign-in, writes
through its configured monitoring role and reads through its workspace role.
Workspace read access is broader than this website's selected columns.
Keep the workspace dedicated and document exact grants in operations.

## Recorded live evidence: 3 December 2026

Foundry `certificate-agent:3` reported hosting mode
`foundry-hosted-agent-framework` and `practiceModel=false`. The hosted process
enrolled its CSR, registered the public certificate on the user-owned
blueprint, and freshly verified access. These identify the captured runtime,
not a permanent “latest version.” Read future versions and source revisions
from actual status and the generated build stamp.

These traces record independent real access results.

| Check | Trace ID | Stored result |
|---|---|---|
| First hosted two-flow run | `77f7c9cfb8cf6c3eb66212e283edc057` | Flow A 200; network mTLS Flow B 200 |
| First key after replacement and retirement | `10f4faaa10b109115b021c906e3afd4e` | Fresh token request 401; mTLS 403 |
| Live browser run of replacement | `5f1dec413b95dc2e9cdf191b51c1ab54` | Both flows 200 |

For the first run, operators executed the **exact decoded Azure Monitor link
queries**, not approximate queries written afterward.

| Link | Returned span ID | Stored rows selected |
|---|---|---|
| Flow A | `b8f5f48268471ff3` | 1 |
| Flow B | `36fce4a967635585` | 1 |

The browser's two per-flow link addresses and its whole-run link exactly
matched the actual returned URLs. Twelve desktop/320-pixel, light/dark
screenshots showed no overflow or script errors.

The complete stored browser trace had **four spans**:

1. Three approved custom request rows: `agent_request` and two `access_check`
   rows.
2. One standard SDK `execute_tool` / `Run_CheckMaintenance_0` metadata span,
   without `demo.event`.

The fixed reader intentionally returned the approved three, not all four.
Operators inspected `pack_all()` over **all four stored rows**.
`pack_all()` includes every column in the selected rows, including their
property bags. The made-up credential marker had **zero matches**.
The caller trace marker beginning `111...` also had **zero matches**.

This verifies the tested rows and markers. It does not establish that all
platform traces have only eight properties or promise the absence of every
possible sensitive value in all historical or future diagnostics.

A separate target check sent a public `X-ARR-ClientCert` header without TLS
private-key proof. It returned HTTP 401. The
[code tour](../code-tour.md#recorded-live-verification-3-december-2026)
records the certificate IDs, replacement, and guarded legacy-file cleanup.

## Repeat the check after a release

1. Read actual hosting mode, runtime version, and practice/live status.
2. Run each flow. Open the exact returned link after ingestion and confirm
   the matching stored span.
3. Run both and compare the two flow spans with the whole-run trace.
4. Confirm the fixed reader's three approved rows separately from any
   additional SDK/platform spans.
5. Test a retired credential and a forged public header without TLS key
   possession. Record the actual denials, not an assumed failure.
6. Search complete stored rows for unique made-up credential and caller
   context markers. Inspect extra metadata rather than hiding it.

Queues, crashes, network failures, missing roles, retention, sampling changes,
and workspace caps can prevent records from being stored. These logs are
operational evidence, not an immutable compliance audit.

## Generic certificate lifecycle events

The CA keeps these events in its own public JSON inventory. It does not send
the full inventory to the agent's named request logger.

| Event | Trigger | Stored properties | Destination |
|---|---|---|---|
| `enrolled` | Signed CSR accepted and public certificate issued | Time, certificate ID, generic owner reference, fixed detail | CA inventory |
| `downloaded` | Certificate download API returns a public format | Time, certificate ID, owner reference, selected public format | CA inventory |
| `renewed` | Replacement CSR accepted | Time, replacement certificate ID, owner reference, fixed detail | CA inventory |
| `revoked` | Supported revocation reason stops the public record | Time, certificate ID, owner reference, fixed reason | CA inventory |
| `retired` | Superseded or retired record | Time, certificate ID, owner reference, fixed reason | CA inventory |
| `expired` | A read detects an expired active certificate | Time, certificate ID, owner reference, fixed detail | CA inventory |

Saving already-returned public PEM in the browser creates no extra download
API event. The lifecycle event contract contains no consumer private key,
CSR payload, child identity ID, or parent blueprint ID. Owner references
are generic labels, not authorization proof. Use made-up values only.

See [running costs](../cost/README.md), [known issues](../operations/known-issues.md),
and [Azure Monitor OpenTelemetry](https://learn.microsoft.com/azure/azure-monitor/app/opentelemetry-enable).
