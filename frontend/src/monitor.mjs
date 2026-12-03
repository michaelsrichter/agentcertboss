export async function showMonitor(doc, { api, escapeHtml: esc, formatDate }) {
  const content = doc.querySelector('#content');
  const status = await api('/v1/monitor/status');
  content.innerHTML = `<p class="eyebrow">Request logs</p><h1>See the request. Not the key.</h1>
    <p class="intro">A log is a short record of what happened. Azure Monitor stores these records so you can check a run later.</p>
    <section class="card"><h2>What leaves this app?</h2>
    <p>Only a small set of fields can be sent. A trace ID is a random code that links the steps of one run.</p>
    <p><strong>Saved:</strong> ${status.savedFields.map(field => esc(({ traceId: 'trace ID', statusCode: 'HTTP result', durationMs: 'time in milliseconds', outcome: 'result', release: 'app version' })[field] ?? field)).join(', ')}.</p>
    <p><strong>Not saved in this request log:</strong> ${status.excluded.map(esc).join(', ')}.</p>
    <p>The logger never receives these excluded values. It does not collect them and then try to hide them.</p>
    <p><a href="/reference/docs/telemetry/events.html">How the log works and how to check it</a> ·
    <a href="/foundry">Run an agent check</a></p></section>
    <section class="card"><h2>Records read back from Azure Monitor</h2>
    <p id="monitor-state" role="status">${status.enabled ? 'Logging is enabled. Read the cloud records below.' : 'Azure logging is off here. No cloud delivery is claimed.'}</p>
    <p>This view uses a fixed read-only query. It shows the latest 50 safe rows from the last 24 hours.</p>
    <p>New records may take a few minutes to arrive. Refresh does not run the model or send a new request.</p>
    <p>HTTP 200 means the API allowed the call. HTTP 401 or 403 means access was blocked.
    No HTTP response means there was no reply to judge, such as when a certificate check stops the connection.</p>
    <button id="monitor-refresh" ${status.enabled ? '' : 'disabled'}>Read cloud logs</button>
    <p id="monitor-scroll-help" class="muted">On small screens, swipe or scroll across the table to see every field.</p>
    <div id="monitor-rows" class="table-wrap" role="region" aria-label="Stored request logs" aria-describedby="monitor-scroll-help" tabindex="0"></div></section>
    <details class="card"><summary>Local records are not proof of cloud delivery</summary>
    <p>These are the last steps this worker prepared. A record here does not prove Azure Monitor has stored it.</p>
    <pre id="monitor-local"></pre></details>
    <details class="card"><summary>Limits of this check</summary>
    <p>This page shows only the safe request-log fields. It is not a full Azure dashboard or a search of every old log.
    Tests check what the logger sends. A live test also checks that a made-up credential marker is absent from the stored run.</p>
    <p>Other Azure audit records follow their own rules. No check can promise that every future code or setup change is safe.</p></details>`;
  doc.querySelector('#monitor-local').textContent = JSON.stringify(status.recentLocalEvents, null, 2);
  const refresh = doc.querySelector('#monitor-refresh');
  refresh.onclick = async () => {
    refresh.disabled = true;
    const state = doc.querySelector('#monitor-state');
    state.textContent = 'Reading Azure Monitor. This does not call the agent.';
    try {
      const result = await api('/v1/monitor/logs');
      state.textContent = `Read from Azure Monitor at ${formatDate(result.queriedAt)}. ${result.rows.length} stored rows returned.`;
      doc.querySelector('#monitor-rows').innerHTML = result.rows.length
        ? `<table><thead><tr><th>Time</th><th>Step</th><th>Flow</th><th>Result</th><th>Time (ms)</th><th>Trace ID</th><th>App version</th></tr></thead><tbody>${result.rows.map(row =>
          `<tr><td>${esc(formatDate(row.time))}</td><td>${esc(row.step === 'agent_request' ? 'Agent run' : 'Access check')}</td><td>${esc(({ both: 'Both flows', entra_token: 'Entra token', direct_mtls: 'Mutual TLS' })[row.flow])}</td><td>${esc(row.outcome.replaceAll('_', ' '))}${row.statusCode ? ` · HTTP ${esc(row.statusCode)}` : ''}</td><td>${esc(row.durationMs)}</td><td><code>${esc(row.traceId)}</code></td><td><code>${esc(row.release?.slice(0, 7))}</code></td></tr>`).join('')}</tbody></table>`
        : '<p>No matching cloud rows yet. Run an agent check, allow a few minutes, then read the logs again.</p>';
    } catch (error) {
      state.textContent = `Could not read cloud logs. ${error.message}`;
      doc.querySelector('#monitor-rows').replaceChildren();
    } finally { refresh.disabled = false; }
  };
}
