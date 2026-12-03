import { api, escapeHtml as h, isActive, formatDate, initializeShell, loadBuild } from '../shared/common.mjs';
import { showMonitor } from './monitor.mjs';

const defaultPki = 'https://app-certboss-personal-xdpj7n.azurewebsites.net';
export function safeHttps(value, hosts) {
  try {
    if (typeof value !== 'string' || /[\u0000-\u0020\u007f\\]/u.test(value)) return null;
    const url = new URL(value);
    return url.protocol === 'https:' && !url.username && !url.password && (!hosts || hosts.includes(url.hostname)) ? url.href : null;
  } catch { return null; }
}
const usable = credential => isActive(credential?.record);
const verified = credential => credential?.registration === 'verified' && usable(credential);
const hostingReady = state => state.enabled && state.hostingStatus === 'active' && state.hostingMode === 'foundry-hosted-agent-framework';

export function traceEvidence(outcome, label) {
  // The server returns the correlation ID and portal URL. Never create an ID
  // here: a browser-generated value would not prove the remote call happened.
  const trace = typeof outcome?.traceId === 'string' && outcome.traceId.trim() ? outcome.traceId : null;
  if (!trace) return '<p class="muted">No trace ID returned for this step.</p>';
  const url = safeHttps(outcome.azureMonitorUrl, ['portal.azure.com', 'portal.azure.us']);
  return `<p>OpenTelemetry Trace ID<br><code>${h(trace)}</code></p>${outcome.spanId ? `<p>Span ID: <code>${h(outcome.spanId)}</code></p>` : ''}
    ${url ? `<p><a href="${h(url)}" target="_blank" rel="noopener noreferrer">Open ${h(label)} in Azure Monitor</a></p>` :
    '<p class="muted">No Azure Monitor link returned for this step.</p>'}`;
}
export function renderResult(result, requestedFlow) {
  const evidence = (key, title, outcome, requested) => `<article class="flow-evidence" id="${key}-result"><h3>${title}</h3>
    <span class="badge ${outcome?.statusCode === 200 ? 'active' : 'denied'}">${!requested ? 'Not run' :
      outcome?.statusCode === 200 ? 'Allowed · HTTP 200' :
      outcome?.statusCode === 0 ? 'Connection failed · no HTTP response' :
      outcome?.statusCode ? `Denied or failed · HTTP ${h(outcome.statusCode)}` : 'No evidence returned'}</span>
    ${requested && outcome?.stage ? `<p>${h(outcome.stage)}</p>` : ''}
    ${requested ? traceEvidence(outcome, title.startsWith('Flow A') ? 'Flow A' : 'Flow B') : ''}</article>`;
  const tool = result.tool;
  return `<p class="eyebrow">Returned evidence · not model prose</p><h2>What actually happened?</h2>
    <div class="flow-evidence-grid">${evidence('flow-a', 'Flow A · token', tool?.token, requestedFlow !== 'mtls')}${evidence('flow-b', 'Flow B · network mTLS', tool?.mtls, requestedFlow !== 'token')}</div>
    <p class="muted">One successful flow does not prove the other. These results describe this attempt, not future access.</p>
    <details><summary>Whole-run trace</summary>${traceEvidence(tool?.monitoring, 'this run')}</details>
    <p class="trace-help">Azure sign-in and workspace permissions are required. Cloud records may take a few minutes to arrive.
    A trace ID alone does not prove Azure Monitor stored the record. Open the link and check the matching steps.</p>
    <section class="model-section"><p class="eyebrow">Model-written explanation · not access proof</p><h3>Agent answer</h3>
    <p class="model-answer">${h(result.answer || 'No answer returned.')}</p></section>
    <details><summary>Raw returned evidence and model usage</summary><pre>${h(JSON.stringify({ tool: result.tool, runtime: result.runtime, usage: result.usage }, null, 2))}</pre></details>`;
}

const workflow = `<section class="card lifecycle-map"><div class="bar"><div><p class="eyebrow">Design map · not live progress</p><h2>Where the key travels — and where it does not</h2></div></div>
  <ol class="journey agent-journey">
  <li><strong>Create the key inside Foundry</strong><p>The .NET hosted process creates a private key and signing request. The model and browser never receive the key.</p></li>
  <li><strong>Send only the public request</strong><p>A certificate signing request (CSR) crosses the network to the separate, generic certificate authority (CA).</p></li>
  <li><strong>Receive a public certificate</strong><p>The CA checks its policy and signs the public half. It knows an owner reference, not a directory identity.</p></li>
  <li><strong>Protect the complete credential</strong><p>The agent owner stores the private key and signed public certificate in protected storage. The CA cannot recover that key.</p></li>
  <li><strong>Register the public half</strong><p>The agent app registers its public certificate on the chosen, user-owned Entra parent blueprint. Its child Agent ID names the workload.</p></li>
  <li><strong>Flow A: ask for tokens</strong><p>The key signs a short-lived proof. Entra issues parent token T1, then child token T2. A remote maintenance API checks T2.</p></li>
  <li><strong>Flow B: prove key ownership</strong><p>The same private key proves ownership during a real network mutual TLS (mTLS) connection to a separate target host of this .NET app.</p></li>
  <li><strong>Check before allowing access</strong><p>App Service ends TLS and forwards the client certificate. The app checks issuer chain, dates, active inventory, and the verified identity mapping.</p></li>
  </ol><p class="muted">Transport Layer Security (TLS) protects a connection. Mutual TLS checks certificates on both sides.
  A public certificate or a made-up identity label alone grants no permission.</p></section>
  <aside class="identity-note"><strong>Two identities, two jobs.</strong> Azure's managed runtime identity reaches the model, certificate service, Key Vault, Graph, and logs.
  The chosen workload certificate proves maintenance API access. Foundry's own platform-managed blueprint credential is separate and is not exported or replaced.
  This demo explicitly assigns a user-owned workload blueprint and child identity for the certificate flows.</aside>`;

export async function start(doc = document) {
  initializeShell(doc);
  const content = doc.querySelector('#content');
  const error = doc.querySelector('#error');
  let state;
  let selected = '';
  let busy = false;
  const fail = exception => { error.hidden = false; error.textContent = exception.message; };
  const operate = async (message, work, isRun = false) => {
    if (busy) return;
    busy = true;
    error.hidden = true;
    const buttons = [...content.querySelectorAll('button,select,input')].map(button => [button, button.disabled]);
    buttons.forEach(([button]) => { button.disabled = true; });
    doc.querySelector('#agent-progress').textContent = message;
    if (isRun) doc.querySelector('#agent-result').innerHTML = '<div class="skeleton" role="status" aria-label="Waiting for the hosted agent"></div><p>Waiting for the hosted agent and its tool. No result has returned for this attempt.</p><p>The interface waits for one complete response; it does not invent intermediate steps.</p>';
    try { await work(); }
    catch (exception) {
      fail(exception);
      if (isRun) doc.querySelector('#agent-result').innerHTML = '<p class="empty">No result returned for this attempt. Read the error above, then retry. No successful authentication is assumed.</p>';
    } finally {
      busy = false;
      buttons.forEach(([button, disabled]) => { if (button.isConnected) button.disabled = disabled; });
      const progress = doc.querySelector('#agent-progress');
      if (progress) progress.textContent = '';
    }
  };
  async function load() {
    state = await api('/v1/agent/status');
    const credentials = state.credentials || [];
    if (!credentials.some(item => item.certificateId === selected))
      selected = credentials.findLast(verified)?.certificateId || '';
    const current = credentials.find(item => item.certificateId === selected);
    const ready = hostingReady(state);
    const signer = credentials.find(item => item.certificateId !== selected && verified(item));
    const pkiUrl = safeHttps(state.pkiUrl) || defaultPki;
    const hosting = ({ active: 'Active — run a check for current proof', blocked: 'Blocked — no hosted run is claimed', 'not-deployed': 'Not deployed — no hosted run is claimed' })[state.hostingStatus] || 'Unknown — no hosted run is claimed';
    content.innerHTML = `<section class="workspace-hero agent-hero"><div><p class="eyebrow">Certificate Agent Lab</p>
      <h1>One key.<br>Two real access checks.</h1><p class="intro">Let a hosted agent check a made-up pump. Compare a signed access token with a certificate-checked connection.</p></div>
      <a class="button-link secondary-link" href="${h(pkiUrl)}" target="_blank" rel="noopener noreferrer">Open certificate service ↗</a></section>
      <aside class="boundary-notice"><strong>Separate app. Separate certificate owner.</strong><p>The generic certificate service signs public certificates.
      This agent app owns private keys, directory registration, and access checks. No real equipment is controlled.</p>
      <p>Maintenance data is simulated. Authentication must run for real; a model answer is not proof of access.</p></aside>
      <section class="card hosting-state" role="status"><p class="eyebrow">Reported platform state</p><h2>Foundry hosting: ${h(hosting)}</h2>
      <p>${ready ? 'The service reports a .NET Microsoft Agent Framework process hosted by Foundry Agent Service. Check each run below.' :
        'The hosted runtime is not ready. Controls stay off. A local process or a model deployment is not proof of Foundry hosting.'}</p>
      <details><summary>Hosting and identity details</summary><dl><dt>Hosting mode</dt><dd><code>${h(state.hostingMode)}</code></dd>
      <dt>Project endpoint</dt><dd><code>${h(state.projectEndpoint || 'Not configured')}</code></dd><dt>Agent and version</dt><dd><code>${h(state.agentName)} : ${h(state.agentVersion)}</code></dd>
      <dt>Chosen workload child Agent ID</dt><dd><code>${h(state.agentIdentityId)}</code></dd><dt>Chosen user-owned parent blueprint ID</dt><dd><code>${h(state.agentIdentityBlueprintId)}</code></dd></dl>
      <p>These are the workload identities assigned to this demo, not Foundry's separate platform-managed credential.</p></details></section>
      <div class="grid run-grid"><section class="card"><p class="eyebrow">Live controls</p><h2>Run a maintenance check</h2>
      <p>The tool uses one selected certificate for both flows. It does not send its key or tokens to the model.</p>
      ${!credentials.some(verified) ? '<p class="credential-warning">No verified, active certificate is in date. Create or inspect a pending credential, then verify registration.</p>' : ''}
      <label for="agent-certificate">Workload certificate</label><select id="agent-certificate">${!selected ? '<option value="">Select a certificate</option>' : ''}${credentials.map(item => `<option value="${h(item.certificateId)}"${item.certificateId === selected ? ' selected' : ''}>${h(item.certificateId)} · ${h(item.registration)}${usable(item) ? '' : ' · inactive or out of date'}</option>`).join('')}</select>
      <p class="muted">Expired certificates are never selected by default. You may select one explicitly to test denial.</p>
      <label for="agent-asset">Made-up pump ID</label><input id="agent-asset" value="P-103" maxlength="10" pattern="[A-Z]-[0-9]{1,8}">
      <div class="actions run-actions"><button data-run="both"${ready && current ? '' : ' disabled'}>Run both</button>
      <button data-run="token" class="secondary"${ready && current ? '' : ' disabled'}>Flow A only</button>
      <button data-run="mtls" class="secondary"${ready && current ? '' : ' disabled'}>Flow B only</button></div>
      <p id="agent-progress" role="status" aria-live="polite"></p>
      <p class="muted">Paid attempts this UTC month, at last refresh: ${h(state.monthlyCallAttempts ?? 'Unavailable')} / ${h(state.monthlyCallLimit ?? 'Unavailable')}. Failed attempts count too. Certificate controls do not call the model.</p>
      <div class="actions"><button id="agent-refresh" class="secondary">Refresh status</button><button id="clear-result" class="secondary">Clear run result</button></div>
      <details><summary>Manage the agent-owned certificate</summary><p>The owner creates the private key in the hosted process. Only the public request goes to the CA.</p>
      <div class="actions"><button id="agent-enroll"${ready && !credentials.some(usable) ? '' : ' disabled'}>Create certificate</button>
      <button id="agent-register" class="secondary"${ready && usable(current) && current?.registration === 'pending-registration' ? '' : ' disabled'}>Register public key</button>
      <button id="agent-verify" class="secondary"${ready && usable(current) ? '' : ' disabled'}>Verify registration</button>
      <button id="agent-renew" class="secondary"${ready && verified(current) ? '' : ' disabled'}>Create replacement</button>
      <button id="agent-retire" class="danger"${ready && current && current.registration !== 'removed' && signer ? '' : ' disabled'}>Retire selected</button></div>
      <p>Registration changes the parent blueprint, not the child identity. A generated key ID is not proof that Graph accepted it.</p>
      <p>If a certificate is still active, create a replacement instead of another first certificate.</p>
      <p>Keep a verified replacement before retiring a working key. Already-issued tokens can keep working until they expire.</p>
      <p>First registration may need an operator. This page never grants directory permissions.</p></details></section>
      <section class="card evidence-panel"><div id="agent-result" aria-live="polite"><p class="eyebrow">Observed results</p><h2>No run yet</h2><p class="empty">Run a flow to see returned access evidence and its Azure Monitor trace. Nothing is replayed or invented.</p></div></section></div>
      <section class="card"><p class="eyebrow">Current saved state · not a run timeline</p><h2>Credential milestones</h2>
      <ol class="milestones"><li><strong>${current?.record ? 'Public certificate record returned' : 'No public certificate selected'}</strong></li>
      <li><strong>Directory registration: ${h(current?.registration || 'Not selected')}</strong></li>
      <li><strong>Access evidence: run a flow above</strong></li></ol>
      <details><summary>Selected public certificate details</summary><p>Certificate ID: <code>${h(current?.certificateId)}</code></p>
      <p>Graph public-key ID: <code>${h(current?.graphKeyId || 'Not registered')}</code></p>
      <p>SHA-256 fingerprint: <code>${h(current?.record?.thumbprintSha256 || 'Unavailable')}</code></p>
      <p>Expires: ${h(current?.record ? formatDate(current.record.notAfter) : 'Unavailable')}</p></details></section>
      ${workflow}<aside class="reference-strip"><strong>Follow the implementation</strong><a href="/reference/docs/code-tour.html">Code tour →</a><a href="/reference/docs/architecture/diagram.html">System diagrams →</a><a href="/monitor">Safe request logs →</a></aside>`;
    doc.querySelector('#agent-certificate').onchange = event => {
      selected = event.target.value;
      return operate('Reading the selected public credential…', load);
    };
    doc.querySelector('#agent-refresh').onclick = () => operate('Reading hosted runtime state…', load);
    doc.querySelector('#clear-result').onclick = () => {
      doc.querySelector('#agent-result').innerHTML = '<h2>Run result cleared</h2><p>This clears only the page. It does not delete certificates or cloud logs.</p>';
    };
    doc.querySelector('#agent-enroll').onclick = () => operate('Waiting for key creation inside the hosted process…', async () => {
      const result = await api('/v1/agent/enroll', {});
      selected = result.certificateId || result.certificate?.certificateId || '';
      await load();
    });
    for (const verb of ['register', 'verify', 'renew', 'retire']) {
      doc.querySelector(`#agent-${verb}`).onclick = () => {
        if (verb === 'retire' && !doc.defaultView.confirm('Retire this certificate and remove its public credential from the parent blueprint?')) return;
        return operate(`Waiting for certificate ${verb}…`, async () => {
          const result = await api(`/v1/agent/${encodeURIComponent(selected)}/${verb}`, {});
          if (verb === 'renew') selected = result.certificateId || result.certificate?.certificateId || selected;
          await load();
        });
      };
    }
    doc.querySelectorAll('[data-run]').forEach(button => {
      button.onclick = () => operate('Waiting for Foundry, the tool, and the selected remote access check…', async () => {
        const flow = button.dataset.run;
        const result = await api('/v1/agent/run', { certificateId: selected, assetId: doc.querySelector('#agent-asset').value, flow });
        doc.querySelector('#agent-result').innerHTML = renderResult(result, flow);
      }, true);
    });
  }
  try {
    const route = doc.defaultView.location.pathname;
    if (route === '/') await load();
    else if (route === '/monitor') await showMonitor(doc, { api, escapeHtml: h, formatDate });
    else if (route === '/status') {
      const [health, status] = await Promise.all([api('/health'), api('/v1/agent/status')]);
      content.innerHTML = `<p class="eyebrow">Health · no model call</p><h1>A running website is not a hosted agent.</h1><section class="card"><p>Website process: ${h(health.status)}.</p><p>Foundry hosting: <strong>${h(status.hostingStatus)}</strong>.</p><p>Hosting mode: <code>${h(status.hostingMode)}</code>.</p><p>These are reported state checks. <a href="/">Run a flow</a> for current access evidence.</p></section>`;
    } else if (route === '/about') content.innerHTML = `<p class="eyebrow">How it works</p><h1>A certificate belongs to its owner.</h1>${workflow}<section class="card"><h2 id="privacy">Privacy</h2><p>Use made-up pump IDs only. The model gets a short task and safe results, not keys or tokens. The owner protects its certificate bundle. Safe request logs contain trace IDs, timings, and outcomes, not credentials. The cookie belongs only to this host. Theme choice is stored in this browser.</p><h2 id="terms">Terms of use</h2><p>For demo purposes only. No real equipment is connected. A blocked or undeployed hosted agent is not presented as a working Foundry flow.</p></section>`;
    else if (route === '/reference') content.innerHTML = '<p class="eyebrow">Technical reference</p><h1>Inside Certificate Agent Lab</h1><section class="card"><ul><li><a href="/reference/docs/index.html">All documentation</a></li><li><a href="/reference/docs/architecture/diagram.html">System diagrams</a></li><li><a href="/reference/docs/code-tour.html">Code tour</a></li><li><a href="/reference/docs/telemetry/events.html">Trace fields and cloud checks</a></li></ul></section>';
    else throw new Error('This page is not part of the agent lab. Use the main navigation.');
  } catch (exception) {
    fail(exception);
    content.innerHTML = '<section class="card"><h1>Could not load the agent lab</h1><p>Sign in again or check service health, then reload. No hosted run is claimed.</p><a href="/status">Service health</a></section>';
  } finally { content.setAttribute('aria-busy', 'false'); }
  await loadBuild(doc);
}
if (typeof document !== 'undefined') start();
