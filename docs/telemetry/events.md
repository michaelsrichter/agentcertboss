# Safe traces and public certificate events

A **trace** links the steps of one request. A **span** records one step.
**OpenTelemetry** supplies trace and span identifiers and sends approved
fields to **Application Insights**. Its linked **Log Analytics workspace**
stores records that **Azure Monitor** can query.

The agent application records actual selected access checks. The generic
certificate service keeps a separate public lifecycle history. A model answer
or local prepared event is not cloud-storage proof.

## Agent request events

These fixed events are written by `backend/CertificateAgent/RequestTelemetry.cs`.
Their source is `CertificateAgent.SafeRequests`. The resource's
`service.name` is `certificate-agent-runtime`. They contain no prompt or
credential content.

Only this custom safe source is exported. Agent Framework's own sources,
automatic HTTP or body instrumentation, and general `ILogger` application-log
sources are deliberately not exported. A custom span with a `gen_ai.*`
label does not mean broad framework tracing is enabled.

| Event / span | Trigger | Approved properties | Destination |
|---|---|---|---|
| `agent_request` / `invoke_agent` | A hosted run completes or fails | Trace ID, selected flow, duration, fixed outcome, release; status zero means no run-level HTTP result | Azure Monitor when enabled; bounded in-memory recent rows |
| `access_check` / `certificate_flow` | A selected token or mTLS check finishes | Trace ID, span ID, fixed flow, returned HTTP status or zero, duration, fixed outcome, release | Same exporter and bounded local rows |

`token` runs only Flow A. `mtls` runs only Flow B. `both` runs both.
The log's flow values are `entra_token`, `direct_mtls`, and `both`.
There is no fabricated access event for a skipped flow.

The run and its completed checks share a trace ID. Each check has its own
span ID and returned Azure Monitor link. Status zero means **no HTTP
response**, such as a TLS handshake failure, not “HTTP 0.”

The `time` column has two related meanings. A cloud row uses the span's
**start** time from `TimeGenerated`. A local prepared event records when
that step **finished**. They need not have identical timestamps. Match
trace ID and span/result details rather than comparing the two times exactly.

These are the custom span attributes used by the safe query.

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
fields include `service.name` and `service.version`. Trace ID and span ID are
OpenTelemetry context, not model-generated fields.

No `gen_ai.*` prompt, answer, message, tool-argument, or model-content field
is collected by this safe logger. Token usage returned to the browser is
not automatically exported as a request-log event. Broader framework,
HTTP, or application-log export is not part of this design.

```source-snippet
{"file":"backend/CertificateAgent/RequestTelemetry.cs","anchor":"private void Write(Activity? activity, ActivityTraceId traceId, string step, string flow,","lines":21}
```

## What stays out

The logger has no input for website passwords, private keys, public certificate
blobs, PFX bundles, signed assertions, access tokens, request headers or bodies,
prompts, answers, raw exceptions, agent IDs, or blueprint IDs. It accepts
fixed event names and numbers instead of collecting rich content and trying
to remove secrets afterward.

Caller trace state and baggage, extra caller-supplied context, are not copied
into the safe request source. The runtime starts a fresh context. Broad HTTP,
body, console, model-content, or automatic diagnostic capture must not be
enabled as an accidental second pipeline. Azure platform audit records have
their own rules.

Browser theme changes stay in local storage. The UI sends only the selected
certificate ID, made-up asset ID, and flow in the run request; it does not send
a separate browser analytics event.

## Direct links for both real flows

The agent evidence panel uses the returned `traceId`, `spanId`, and
`azureMonitorUrl` for each step. The labels are **Open Flow A in Azure Monitor**
and **Open Flow B in Azure Monitor**. They open a new tab with
`rel="noopener noreferrer"`. Unsafe or absent URLs do not become links.
A skipped flow shows “Not run,” not a sample trace.

`TraceLinks.AzureMonitor` validates the configured workspace resource ID and
actual identifiers. It builds a fixed query for that trace and optional
span, then compresses and encodes the query for Azure's shared-query blade.
This happens in backend code, not in the model or browser.

The per-flow query currently compares raw `Id` to the returned 16-character
span ID. Its match against the Azure SDK's stored dependency-ID format still
needs a live check. A valid-looking URL or an empty query result does not
settle that question. The whole-run link filters by `OperationId` without
the span filter and can help compare the actual stored IDs.

Opening the link requires Azure sign-in and workspace permissions, such as
Log Analytics Reader. Cloud ingestion can take a few minutes. A trace ID alone
does not prove Azure stored anything. Check that the opened query returns the
expected span, result, and release.

## Fixed cloud read-back

The agent host exposes `/v1/monitor/status` and `/v1/monitor/logs`.
The status lists approved and excluded fields and labels local prepared rows
as **not ingestion proof**.

The reader runs one fixed query for the latest 50 safe rows from the last
24 hours. Its canonical filter is
`AppRoleName == "certificate-agent-runtime"`, followed by the two approved
`demo.event` values. Historical monolith traces are intentionally excluded.
Callers cannot submit their own query. The server validates returned
fields and caches the result briefly. The browser never receives an Azure
read token.

```source-snippet
{"file":"backend/CertificateAgent/MonitorReader.cs","anchor":"public const string Query =","lines":12}
```

The runtime's managed identity, an Azure-managed software sign-in, writes
through its configured monitoring role and reads through its workspace role.
Workspace read access is broader than this website's selected columns.
Keep the demo workspace dedicated and document exact grants in operations.

## Verify the new deployment

1. Check that status reports the actual Foundry-hosted runtime active.
2. Run Flow A. Open its returned Azure Monitor link after ingestion.
3. Run Flow B. Open its separate link. Confirm a network mTLS result, not a
   CA-host loopback call or a copied prior result.
4. Run both and confirm the two spans under the returned whole-run trace.
   Check that each per-flow link's raw span filter matches the SDK's stored
   `Id` format; do not assume URL generation proves that match.
5. Deliberately select an expired or retired credential. Check the returned
   denial or connection failure and its stored trace.
6. Inspect stored records for a made-up credential marker sent only in a test
   header. It must not appear in the export.

Old combined-application runs do not verify the new hosted deployment.
No historical trace is silently reused as current evidence.

At the 3 December 2026 checkpoint, the new hosted deployment is still in
progress. Successful package compilation does not establish a stored trace
from either live flow. Keep final hosting and ingestion claims pending until
the new runtime and its cloud rows have been verified.

Export queues, crashes, network failures, missing roles, retention, sampling
changes, and daily workspace caps can prevent records from being stored.
This is an operational proof view, not an immutable compliance audit.

## Generic certificate lifecycle events

The CA keeps these events in its own public JSON inventory. It does not send
the full inventory to the agent request exporter.

| Event | Trigger | Stored properties | Destination |
|---|---|---|---|
| `enrolled` | Signed CSR accepted and public certificate issued | Time, certificate ID, generic owner reference, fixed detail | CA inventory |
| `downloaded` | Certificate download API returns a public format | Time, certificate ID, owner reference, selected public format | CA inventory |
| `renewed` | Replacement CSR accepted | Time, replacement certificate ID, owner reference, fixed detail | CA inventory |
| `revoked` | Supported revocation reason stops the public record | Time, certificate ID, owner reference, fixed reason | CA inventory |
| `retired` | Superseded or retired record | Time, certificate ID, owner reference, fixed reason | CA inventory |
| `expired` | A read detects an expired active certificate | Time, certificate ID, owner reference, fixed detail | CA inventory |

Saving the already-returned public PEM in the browser does not call the
download API and therefore creates no extra download event.

No consumer private key, CSR payload, child identity ID, or parent blueprint
ID is part of this event contract. Generic owner references are labels, not
authorization proof. Use made-up values only.

See [running costs](../cost/README.md), [known issues](../operations/known-issues.md),
and the [code tour](../code-tour.md). Official reference:
[Azure Monitor OpenTelemetry](https://learn.microsoft.com/azure/azure-monitor/app/opentelemetry-enable).
