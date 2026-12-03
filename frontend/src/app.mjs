import { showFoundry } from './foundry.mjs';

export const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, char =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]);
export const isActive = record => ['issued', 'renewed'].includes(record.status) && new Date(record.notAfter).valueOf() > Date.now();
export function summarize(records) {
  return { total: records.length, active: records.filter(isActive).length, inactive: records.filter(r => !isActive(r)).length };
}
export function formatDate(value) {
  const date = new Date(value);
  return Number.isNaN(date.valueOf()) ? 'Unavailable' : date.toLocaleString();
}
export async function api(path, body) {
  const response = await fetch(path, body === undefined ? {} : {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body)
  });
  if (!response.ok) {
    const error = await response.json().catch(() => ({}));
    throw new Error(error.message || (response.status === 429 ? 'Too many requests. Wait one minute and try again.' :
      `Request failed (HTTP ${response.status}). Check sign-in and the service health.`));
  }
  return response.json();
}
const badge = record => `<span class="badge ${isActive(record) ? 'active' : 'denied'}">${escapeHtml(['issued', 'renewed'].includes(record.status) && !isActive(record) ? 'expired or invalid date' : record.status)}</span>`;
const heading = (label, title, description) => `<div class="eyebrow">${label}</div><h1>${title}</h1><p class="intro">${description}</p>`;

export async function start(doc = document) {
  const content = doc.querySelector('#content');
  const error = doc.querySelector('#error');
  let records = [];
  let status;
  let selected = '';
  const route = doc.defaultView.location.pathname;
  doc.documentElement.dataset.workspace = route === '/foundry' ? 'agent' : 'pki';
  doc.querySelectorAll('[data-route]').forEach(link => {
    if (link.dataset.route === route) link.setAttribute('aria-current', 'page');
  });
  const themeButton = doc.querySelector('#theme');
  const applyTheme = theme => {
    doc.documentElement.dataset.theme = theme;
    themeButton.textContent = theme === 'dark' ? 'Light mode' : 'Dark mode';
    themeButton.setAttribute('aria-label', `Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`);
  };
  applyTheme(doc.defaultView.localStorage.getItem('theme') || 'light');
  themeButton.onclick = () => {
    const theme = doc.documentElement.dataset.theme === 'dark' ? 'light' : 'dark';
    applyTheme(theme);
    doc.defaultView.localStorage.setItem('theme', theme);
  };
  const showError = exception => {
    error.hidden = false;
    error.textContent = exception.message;
  };
  const action = async (button, progress, operation) => {
    error.hidden = true;
    button.disabled = true;
    const indicator = doc.querySelector('#progress');
    if (indicator) indicator.textContent = progress;
    try { await operation(); }
    catch (exception) { showError(exception); }
    finally {
      button.disabled = false;
      if (indicator?.isConnected) indicator.textContent = '';
    }
  };
  function renderInventory() {
    const counts = summarize(records);
    content.innerHTML = `<section class="workspace-hero pki-hero"><div>${heading('01 / PKI administration · mock console', 'Agent Cert Boss',
      'Manage digital certificates here. Then open the agent workspace to see how one certificate supports two access flows.')}</div>
      <a class="button-link" href="/foundry">Open agent experience <span aria-hidden="true">&rarr;</span></a></section>
      <aside class="boundary-notice" aria-label="Mock and real boundaries"><strong>PKI mock console · real demo certificates</strong><p>This original interface illustrates public key infrastructure (PKI) administration. No live EJBCA deployment is connected.
      The real demo certificate authority (CA) signs certificates. There is no live OCSP, CRL or HSM integration.</p>
      <details><summary>What those limits mean</summary><p>OCSP and CRL are certificate revocation services. HSM means hardware security module, which protects keys in dedicated hardware.
      This demo checks local certificate inventory instead. It is not a production PKI service.</p></details></aside>
      <nav class="workspace-tabs" aria-label="PKI console sections"><a href="#issuer-profile">Issuer &amp; profile</a><a href="#inventory">Inventory</a><a href="#audit">Audit log</a><a href="/reference/docs/code-tour.html">HTML code tour</a></nav>
      <section id="issuer-profile" class="card"><div class="bar section-heading"><div><p class="eyebrow">From request to audit</p><h2>A certificate's journey</h2></div><span class="badge">Explanation · not run progress</span></div>
      <ol class="journey pki-journey">
      <li><strong>Issuer</strong><p>The demo CA signs public certificates. This console does not configure a live enterprise CA.</p></li>
      <li><strong>Enrollment profile</strong><p>The demo uses a short-lived agent certificate profile, not an editable production policy.</p></li>
      <li><strong>Signing request</strong><p>The runtime keeps the private key. A certificate signing request (CSR) carries its public key.</p></li>
      <li><strong>Public certificate</strong><p>The CA signs it. Download the public certificate from inventory; private keys are never downloaded.</p></li>
      <li><strong>Inventory → audit</strong><p>Review expiry, retire access, and inspect recorded lifecycle events below.</p></li></ol></section>
      <div class="metrics"><div class="metric"><span>Inventory records</span><strong>${counts.total}</strong></div><div class="metric"><span>Active &amp; unexpired</span><strong>${counts.active}</strong></div><div class="metric"><span>Stopped or expired</span><strong>${counts.inactive}</strong></div></div>
      <div class="bar" id="inventory"><div><p class="eyebrow">Live demo CA records</p><h2>Certificate inventory</h2></div><div class="actions"><button id="refresh" class="secondary">Refresh</button><button id="enroll">Create demo certificate</button></div></div>
      <p class="muted">“Create demo certificate” creates a scripted runtime credential, not a real child Entra Agent ID.
      Use the <a href="/foundry">agent experience</a> for Foundry, Entra ID and Agent Blueprints.</p>
      <p id="progress" role="status" aria-live="polite"></p>
      <section class="card" aria-label="Certificate inventory"><div class="table-wrap"><table><thead><tr><th>Agent</th><th>Status</th><th class="hide-mobile">Expires</th><th>Actions</th></tr></thead><tbody>${records.map(r =>
        `<tr><td><strong>${escapeHtml(r.agent.agentName)}</strong><br><code>${escapeHtml(r.certificateId.slice(-12))}</code></td><td>${badge(r)}</td><td class="hide-mobile">${escapeHtml(formatDate(r.notAfter))}</td><td><div class="actions"><button class="secondary" data-download="${escapeHtml(r.certificateId)}">Public cert</button>${['issued', 'renewed'].includes(r.status) ? `<button class="danger" data-retire="${escapeHtml(r.certificateId)}">Retire</button>` : ''}</div></td></tr>`).join('')}</tbody></table></div>${records.length ? '' : '<div class="empty">No certificates yet. Create one to start the demo.</div>'}</section>
      <div class="bar" id="audit"><div><p class="eyebrow">Recorded events</p><h2>Recent activity</h2></div><small>Public lifecycle events only. Private keys are never shown.</small></div><section class="card"><ul class="timeline" id="events"><li class="skeleton" aria-label="Loading activity"></li></ul></section>
      <aside class="reference-strip"><strong>Read the implementation</strong><a href="/reference/docs/code-tour.html">HTML code tour &rarr;</a><a href="/reference/docs/api/authentication-stack.html">API / SDK inventory &rarr;</a></aside>`;
    doc.querySelector('#enroll').disabled = !status.enabled;
    doc.querySelector('#refresh').onclick = event => action(event.currentTarget, 'Refreshing inventory...', loadInventory);
    doc.querySelector('#enroll').onclick = event => action(event.currentTarget, 'Generating a key and requesting a certificate...', async () => {
      await api('/v1/demo/enroll', {});
      await loadInventory();
    });
    doc.querySelectorAll('[data-retire]').forEach(button => {
      button.onclick = () => {
        if (!doc.defaultView.confirm('Retire this certificate? Its future API calls will be denied.')) return;
        return action(button, 'Retiring certificate...', async () => {
          await api(`/v1/certificates/${encodeURIComponent(button.dataset.retire)}/revoke`, { reason: 'test_cleanup' });
          await loadInventory();
        });
      };
    });
    doc.querySelectorAll('[data-download]').forEach(button => {
      button.onclick = () => action(button, 'Downloading public certificate...', async () => {
        const result = await api(`/v1/certificates/${encodeURIComponent(button.dataset.download)}/download`, { format: 'pem', includeChain: true });
        const blob = new Blob([atob(result.contentBase64)], { type: 'application/x-pem-file' });
        const url = URL.createObjectURL(blob);
        const link = doc.createElement('a');
        link.href = url; link.download = `${button.dataset.download}.pem`; link.click();
        URL.revokeObjectURL(url);
      });
    });
  }
  async function loadInventory() {
    [records, status] = await Promise.all([api('/v1/certificates'), api('/v1/demo/status')]);
    renderInventory();
    const events = await api('/v1/events');
    doc.querySelector('#events').innerHTML = events.slice(0, 12).map(event =>
      `<li><strong>${escapeHtml(event.eventType)} &middot; ${escapeHtml(event.detail)}</strong><small>${escapeHtml(formatDate(event.timestamp))} &middot; ${escapeHtml(event.certificateId)}</small></li>`).join('') || '<li class="empty">No activity recorded yet.</li>';
  }
  function renderAgent() {
    const available = records.filter(r => status.credentialIds.includes(r.certificateId));
    if (!available.some(r => r.certificateId === selected)) selected = available.find(isActive)?.certificateId || '';
    content.innerHTML = heading('Maintenance agent lab', 'One certificate. Real access.',
      'Ask a demo agent to check a pump. Retire its certificate, then repeat the call to see access denied.') +
      '<div class="flow" aria-label="Request flow"><span>1. Browser asks</span><b aria-hidden="true">&rarr;</b><span>2. Agent presents certificate</span><b aria-hidden="true">&rarr;</b><span>3. API checks access</span></div>' +
      `<div class="grid"><section class="card"><h2>Run a maintenance check</h2><p class="muted">The agent runtime makes a real mutual TLS connection. This is a secure connection where both sides show certificates.</p>
      <label for="certificate">Agent certificate</label><select id="certificate">${!selected ? '<option value="">Select a certificate, or create one first</option>' : ''}${available.map(r => `<option value="${escapeHtml(r.certificateId)}"${r.certificateId === selected ? ' selected' : ''}>${escapeHtml(r.certificateId.slice(-12))} - ${escapeHtml(r.status)}</option>`).join('')}</select>
      <label for="asset">Pump or device ID</label><input id="asset" value="P-103" maxlength="10" pattern="[A-Z]-[0-9]{1,8}" aria-describedby="asset-help"><p id="asset-help" class="muted">For example: P-103. No real equipment is controlled.</p>
      <div class="actions"><button id="call"${selected ? '' : ' disabled'}>Run agent check</button><button id="issue" class="secondary">Create certificate</button></div><p id="progress" role="status" aria-live="polite"></p>
      <details><summary>Certificate controls</summary><p>Rotation creates a new key and certificate. The old one stays active until you retire it.</p><div class="actions"><button id="rotate" class="secondary"${available.some(r => r.certificateId === selected && isActive(r)) ? '' : ' disabled'}>Rotate selected</button><button id="retire" class="danger"${selected ? '' : ' disabled'}>Retire selected</button><button id="reset" class="secondary">Reset demo</button></div><p class="muted">Reset retires this runtime's certificates and forgets their private keys. Audit records remain.</p></details></section>
      <section class="card"><div class="eyebrow">Observed result</div><h2>What did the API decide?</h2><div id="result" aria-live="polite"><div class="empty">Run a check to see a live response.<br>No result has been invented or replayed.</div></div>
      <details><summary>What is real?</summary><ul><li>Real key generation, signed certificates, secure connections, and status checks.</li><li>A scripted agent tool call, not an AI model or published Foundry agent.</li><li>Local identity mapping, not a verified Entra blueprint registration.</li><li>The Entra token path is separate and is not demonstrated here.</li><li>Mutual TLS uses a loopback host listener, not the external App Service edge.</li></ul></details></section></div>`;
    if (!status.enabled) {
      doc.querySelector('#issue').disabled = true;
      showError(new Error('The agent runtime demo is disabled. Set CERT_DEMO_ENABLED=1 and restart the service.'));
    }
    doc.querySelector('#certificate').onchange = event => {
      selected = event.target.value;
      doc.querySelector('#call').disabled = !selected;
      doc.querySelector('#retire').disabled = !selected;
      doc.querySelector('#rotate').disabled = !available.some(r => r.certificateId === selected && isActive(r));
    };
    doc.querySelector('#issue').onclick = event => action(event.currentTarget, 'Generating a private key inside the runtime...', async () => {
      const record = await api('/v1/demo/enroll', {}); selected = record.certificateId; await loadAgent();
    });
    doc.querySelector('#rotate').onclick = event => action(event.currentTarget, 'Creating a replacement certificate...', async () => {
      const record = await api(`/v1/demo/${encodeURIComponent(selected)}/renew`, {}); selected = record.certificateId; await loadAgent();
    });
    doc.querySelector('#retire').onclick = event => action(event.currentTarget, 'Retiring the selected certificate...', async () => {
      await api(`/v1/certificates/${encodeURIComponent(selected)}/revoke`, { reason: 'test_cleanup' }); await loadAgent();
    });
    doc.querySelector('#reset').onclick = event => {
      if (!doc.defaultView.confirm('Retire all certificates held by this runtime and forget their private keys?')) return;
      return action(event.currentTarget, 'Resetting runtime certificates...', async () => { await api('/v1/demo/reset', {}); selected = ''; await loadAgent(); });
    };
    doc.querySelector('#call').onclick = event => action(event.currentTarget, 'Agent is opening a secure connection and waiting for the API...', async () => {
      const result = await api('/v1/demo/call', { certificateId: selected, assetId: doc.querySelector('#asset').value });
      const allowed = result.statusCode === 200;
      doc.querySelector('#result').innerHTML = `<div class="result${allowed ? '' : ' denied'}"><h3>${allowed ? 'Access allowed' : 'Access denied'} &middot; HTTP ${escapeHtml(result.statusCode)}</h3><p>${allowed ? 'The agent proved it holds an active, trusted certificate.' : 'The API did not accept this certificate. An inactive certificate cannot authorize a maintenance check.'}</p><small>Live secure connection &middot; ${escapeHtml(formatDate(new Date().toISOString()))}</small></div><details><summary>Technical response</summary><p>Transport: ${escapeHtml(result.transport)}</p><p>Certificate fingerprint: <code>${escapeHtml(result.thumbprintSha256)}</code></p><pre>${escapeHtml(result.responseBody)}</pre></details>`;
    });
  }
  async function loadAgent() {
    [records, status] = await Promise.all([api('/v1/certificates'), api('/v1/demo/status')]);
    renderAgent();
  }
  async function health() {
    const [live, demo, foundry] = await Promise.all([api('/health'), api('/v1/demo/status'), api('/v1/foundry/status')]);
    content.innerHTML = heading('Operational view', 'Service health', 'A running service does not prove the agent has permission to call every API.') +
      `<section class="card"><h2>Current checks</h2><p>API process: <strong>${escapeHtml(live.status)}</strong></p><p>Scripted runtime: <strong>${demo.enabled ? 'Enabled' : 'Disabled'}</strong></p><p>Entra token validation: <strong>${demo.patternAConfigured ? 'Configured - inspect live evidence below' : 'Not configured'}</strong></p><p>Real Foundry agent: <strong>${foundry.enabled ? `${escapeHtml(foundry.agentName)} : ${escapeHtml(foundry.agentVersion)}` : 'Not configured'}</strong></p><p>Blueprint registration: <strong>${foundry.registrationBlocker === 'untrusted-issuer' ? 'Blocked by corporate trusted-issuer policy' : escapeHtml(foundry.credentials.at(-1)?.registration || 'Not verified')}</strong></p><p>These are configuration and state checks, not a new authentication test. <a href="/foundry">Open real Foundry evidence</a> or run the separate <a href="/agent">scripted mTLS lab</a>. This page does not generate paid model calls.</p></section>`;
  }
  function about() {
    content.innerHTML = heading('How it works', 'A badge for an agent.', 'A certificate is a digital badge. The agent keeps the private key that proves the badge belongs to it.') +
      `<section class="card"><h2>Two clearly separated labs</h2><p>The <a href="/agent">scripted lab</a> uses synthetic identities and real mTLS. Create a certificate, call for P-103, rotate with overlap, then retire the old key and observe denial.</p><p>The <a href="/foundry">Foundry lab</a> uses a real prompt agent, child Entra Agent ID and parent blueprint. Foundry requests one approved tool; the server performs certificate-backed Entra token acquisition and a separate real-mTLS call.</p><h3>Verified personal deployment</h3><p>The personal tenant accepted the public certificate on the real blueprint. Automatic Graph registration, overlap and old-key removal are verified using the documented credential-only PATCH API. Both credentials worked during overlap; after removal the old key returned fresh-token 401 and mTLS 403. The earlier FDPO issuer restriction remains historical; no corporate policy was changed.</p><h3>Explicit permission boundary</h3><p>The hosting identity holds the credential-only Graph permission. It is tenant-wide, not scoped to this blueprint, and is never silently granted by this website. The child has no credential-management permission. Public keys are preserved and read back; pending errors stay visible. Use one controller with no concurrent portal credential edits. Light-use cost remains estimated at USD 25-35/month, with a 1,000-attempt monthly model allowance and a USD 40 budget alert, not a hard billing cap.</p><h3>Private keys stay in the runtime</h3><p>The browser and model receive no private keys or tokens. Scripted keys are memory-only and are lost at restart. Foundry keys are encrypted PFX files on persistent server storage. The certificate's public half belongs on the parent blueprint, not the child identity.</p><p><a href="/reference/docs/code-tour.html">Follow certificate association and authentication through the code</a> &middot; <a href="/reference">Read diagrams, platform benefits, costs and operations</a></p><h3 id="privacy">Privacy</h3><p>Use synthetic data only. The app stores public certificate records and lifecycle events on the server. Foundry receives synthetic asset prompts and safe tool results. Theme preference is saved in your browser; a protected cookie holds your visitor session.</p><h3 id="terms">Terms of use</h3><p>This is a proof of concept, not a production certificate authority. Do not use it with real equipment or sensitive identities.</p></section>`;
  }
  function reference() {
    content.innerHTML = heading('Technical reference', 'How this demo is built',
      'Explore the system maps, follow a certificate through the code, and understand running costs.') +
      `<aside class="reference-strip"><strong>Start here</strong><a href="/reference/docs/code-tour.html">HTML code tour &rarr;</a><a href="/reference/docs/api/authentication-stack.html">API / SDK inventory &rarr;</a></aside>
      <div class="grid"><section class="card"><h2>Explore the architecture</h2><p>See where the app runs and how a certificate becomes proof of an agent's identity.</p><ul><li><a href="/reference/docs/architecture/diagram.html">Color architecture and authentication maps</a></li><li><a href="/reference/docs/architecture/foundry-benefits.html">Why Foundry and Agent ID?</a></li><li><a href="/reference/docs/code-tour.html">Code tour: certificates and access checks</a></li></ul></section><section class="card"><h2>Plan and operate</h2><p>Understand charges, trust boundaries and operator reconciliation.</p><ul><li><a href="/reference/docs/cost/README.html">Costs and usage estimates</a></li><li><a href="/reference/docs/security/auth.html">Authentication and trust</a></li><li><a href="/reference/docs/operations/known-issues.html">Current limits and gaps</a></li></ul></section></div><section class="card"><h2>Full documentation library</h2><p>Every Markdown document is published as a readable page with navigation, tables, and code blocks.</p><p><a href="/reference/docs/index.html">Browse all documentation</a> · <a href="/reference/docs/README.html">Documentation home and standards status</a></p><p>MIT-licensed source: <a href="https://github.com/michaelsrichter/agentcertboss">agentcertboss on GitHub</a>.</p><details><summary>Plain-text compatibility copies</summary><ul><li><a href="/reference/architecture.txt">Architecture text</a></li><li><a href="/reference/authentication.txt">Authentication text</a></li><li><a href="/reference/web-demo.txt">Web demo text</a></li><li><a href="/reference/known-issues.txt">Known issues text</a></li></ul></details></section>`;
  }
  try {
    if (route === '/agent') await loadAgent();
    else if (route === '/foundry') await showFoundry(doc, { api, escapeHtml, formatDate });
    else if (route === '/status') await health();
    else if (route === '/about') about();
    else if (route === '/reference') reference();
    else await loadInventory();
  } catch (exception) {
    showError(exception);
    content.innerHTML = '<section class="card"><h2>Could not load this view</h2><p>Check service health or sign in again, then reload this page.</p><a href="/status">Open health</a></section>';
  } finally { content.setAttribute('aria-busy', 'false'); }
  try {
    const build = await api('/build.json');
    doc.querySelector('#build').textContent = `${build.revision} | ${build.message} | Built ${formatDate(build.builtAt)}. Content current as of that build.`;
  } catch { doc.querySelector('#build').textContent = 'Build details unavailable. This is not a verified release.'; }
}
if (typeof document !== 'undefined') start();
