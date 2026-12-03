# Request logs and certificate events

A **log** is a short record of what happened. **Azure Monitor** keeps these
records in Azure. **Application Insights** receives the request records, and
its linked **Log Analytics workspace** stores them for queries.

Open [Request logs](/monitor) to see the approved fields and read recent rows
back from Azure. This is a safe proof view, not a full Azure dashboard.
It uses the website password. The browser never gets an Azure access token.

## What the request logger saves

The app records one agent run and the result of each completed access check.
All three records share a **trace ID**, a random code that links their steps.
Flow A gets an Entra token. Flow B uses the certificate over mutual TLS.

| Field | Meaning |
|---|---|
| Time | When the cloud trace says the step started; local prepared events use the finish time |
| Trace ID | Random code linking the run and its access checks |
| Step | Fixed name: agent request or access check |
| Flow | Both flows, Entra token, or direct mutual TLS |
| Status code | Actual HTTP result; zero means there was no HTTP result, not “HTTP 0” |
| Duration | Time taken, in milliseconds |
| Outcome | Allowed, denied, failed, or no HTTP response |
| Release | Public source revision that built the running app |

Azure also stores standard trace details, such as a span ID (one step's code),
the fixed service name, and the OpenTelemetry library version. OpenTelemetry
is the library that sends these records. It does not record request content.
The agent-run summary has no HTTP status of its own.

The logger has **no input for a password, token, private key, certificate,
signed assertion, request header or body, prompt, answer, raw error message,
agent ID, or blueprint ID**. It accepts fixed result names and numbers.
It does not collect credentials first and try to remove them later.
An interrupted run is recorded as failed, without the exception text.
The app also starts a fresh trace context. It does not copy a visitor's
trace headers, trace state or baggage into these records.

```source-snippet
{"file":"backend/AgentCertBoss.Api/RequestTelemetry.cs","anchor":"private void Write(Activity? activity, ActivityTraceId traceId, string step, string flow,","lines":21}
```

Only this app's named request source is exported. There is no automatic HTTP,
dependency-body, general application-log, or model-content collection.
The App Service auto-instrumentation extension is removed. Broad HTTP,
console and authentication diagnostic exports are disabled; a raw URL query
could otherwise contain data someone should not have put there. Azure
resource audit logs and platform metrics remain separate.

## How Azure accepts and returns the logs

The hosting managed identity signs in to Azure Monitor. It has **Monitoring
Metrics Publisher** only on this Application Insights resource. Local-key
ingestion is disabled. The connection string selects the destination; it is
not the password used to send logs. Exporter disk retry storage is disabled,
so no extra request-log file is written to the worker.

The same hosting identity has **Log Analytics Reader** on the dedicated demo
workspace. The server runs one fixed read-only query, then returns only the
approved columns. Callers cannot supply a query. Unexpected text in a
result field is rejected, not passed through. Read results are cached for
30 seconds and the API's request limit still applies.

```source-snippet
{"file":"backend/AgentCertBoss.Api/MonitorReader.cs","anchor":"public const string Query =","lines":12}
```

The read role covers the **whole workspace**, not just these columns.
The fixed query and output checks are application controls. They are not an
Azure-enforced column permission. Keep this workspace dedicated to the demo.

## Check that delivery really happened

1. In the [agent workspace](/foundry), choose a working certificate and run
   both flows. Copy the trace ID from the result.
2. Open [Request logs](/monitor), wait a few minutes, and select **Read cloud
   logs**. Find that trace ID and the two separate flow results.
3. If testing an old certificate, expect a denial or a TLS connection failure.
   No HTTP response is different from an API denial.
4. The local-record list only proves that the worker prepared an event.
   The cloud table proves that Azure stored the returned rows. An empty table,
   a setup switch, or a successful agent call alone does not prove delivery.

Unit tests inspect exported trace fields with a made-up credential marker in
the caller's tags and baggage (extra caller context). The marker must not be
exported. The live release check sends a different made-up marker in a request
header, waits for that run's rows, and searches those stored traces for it.
This tests the current path; it is not a promise about every future code change
or every old Azure log.

### Live check on 3 December 2026

A real Foundry run returned HTTP 200 for both certificate flows. Azure stored
three linked records: the agent run, the Entra token check and the mutual TLS
check. An operator searched the complete stored rows, not just this website's
selected columns. The made-up credential marker and caller trace context each
had **zero matches**.

A separate expired-certificate run also reached Azure Monitor: the Entra
check returned 401, and mutual TLS stopped before any HTTP response. The
agent-run summary recorded failed access, not success. This is evidence for
these tested runs, not a scan of all historical Azure records.

## Limits, privacy and cost

The workspace keeps data for 30 days and has a 0.05 GB daily target cap.
A daily cap can take time to stop data, so it is not an exact spending limit.
Only small records are sent. There is no new paid service or hosting worker.
These logs fit within the existing light-use monitoring estimate, but actual
charges still depend on use. See [running costs](../cost/README.md).

Records wait briefly in memory before export. A crash, network failure,
permission problem, or reached workspace cap can lose records. This is not
an immutable compliance audit. Model content and per-model token counts are
not collected by this request logger.

The historical live-demo failure had no request-level cloud trace available
to prove each click's cause. New trace IDs help avoid that gap.
See [expiry recovery and its evidence](../operations/known-issues.md#3-december-2026-expired-credential-recovery).

## Local certificate lifecycle events

The local service writes certificate lifecycle events to its JSON inventory.
These are separate from request logs. It does not send the full inventory
or these lifecycle records to Azure Monitor.

| Event | When it is written | Stored properties |
|---|---|---|
| `enrolled` | A CSR is accepted and a certificate is issued. | Time, certificate ID, agent identity ID, fixed event detail. |
| `downloaded` | Public certificate data is downloaded. | Time, certificate ID, agent identity ID, output format. |
| `renewed` | A replacement certificate is issued. | Time, new certificate ID, agent identity ID, fixed event detail. |
| `revoked` | A certificate is revoked for compromise or withdrawn privilege. | Time, certificate ID, agent identity ID, fixed reason. |
| `retired` | A certificate is retired or superseded. | Time, certificate ID, agent identity ID, fixed reason. |
| `expired` | A read detects an expired certificate. | Time, certificate ID, agent identity ID, fixed event detail. |

The service does not store a CSR or private key in its event log. Events do
include tenant object IDs, so keep the inventory outside source control.
