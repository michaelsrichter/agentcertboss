import { api, escapeHtml as h, isActive, formatDate, initializeShell, loadBuild } from '../shared/common.mjs';

export { api, isActive, formatDate, escapeHtml } from '../shared/common.mjs';
export const summarize = records => ({
  total: records.length,
  active: records.filter(isActive).length,
  inactive: records.filter(record => !isActive(record)).length
});

// A signing request contains a public key. The matching private key must stay
// with its owner; this console never generates, uploads, or downloads that key.
export function csrBase64(value) {
  const text = value.trim();
  if (text.includes('PRIVATE KEY')) throw new Error('Paste a signing request, not a private key. Keep the key with its owner.');
  const body = text.replace(/-----BEGIN (?:NEW )?CERTIFICATE REQUEST-----|-----END (?:NEW )?CERTIFICATE REQUEST-----|\s/g, '');
  if (!body || !/^[A-Za-z0-9+/]+={0,2}$/.test(body) || body.length % 4 !== 0)
    throw new Error('Paste a complete PEM signing request or its base64 contents.');
  return body;
}

export async function start(doc = document) {
  initializeShell(doc);
  const content = doc.querySelector('#content');
  const error = doc.querySelector('#error');
  const route = doc.defaultView.location.pathname;
  const fail = exception => { error.hidden = false; error.textContent = exception.message; };
  const action = async (button, work) => {
    error.hidden = true;
    button.disabled = true;
    doc.querySelector('#progress').textContent = 'Waiting for the certificate service…';
    try { await work(); } catch (exception) { fail(exception); }
    finally {
      button.disabled = false;
      const progress = doc.querySelector('#progress');
      if (progress) progress.textContent = '';
    }
  };
  async function inventory() {
    const [records, issuer, events] = await Promise.all([api('/v1/certificates'), api('/v1/issuer'), api('/v1/events')]);
    const counts = summarize(records);
    content.innerHTML = `<section class="workspace-hero pki-hero"><div><p class="eyebrow">Certificate lifecycle service</p>
      <h1>Agent Cert Boss</h1><p class="intro">Issue public certificates. Track their dates. Revoke a certificate when its owner no longer needs it.</p></div>
      <a class="button-link" href="https://app-certagent-personal-xdpj7n.azurewebsites.net" target="_blank" rel="noopener noreferrer">Certificate consumer demo ↗</a></section>
      <aside class="boundary-notice"><strong>Mock EJBCA service · real demo signatures</strong>
      <p>This original console models a certificate authority (CA), the service that signs public certificates. No live EJBCA product is connected.</p>
      <p>The owner keeps the private key. This service receives only a certificate signing request (CSR) containing its public key.</p>
      <details><summary>Limits of this demo</summary><p>No hardware security module, online certificate status service, or published revocation list is connected.
      Applications must check the current inventory. Use made-up names and systems only.</p></details></aside>
      <section class="card"><p class="eyebrow">One policy, many owners</p><h2>Certificates are not tied to one product</h2>
      <div class="use-cases"><article><h3>Service</h3><p>A stock service proves which software is calling.</p></article>
      <article><h3>Device</h3><p>A demo sensor proves which device is connecting.</p></article>
      <article><h3>Automation</h3><p>A scheduled job proves which process is running.</p></article></div>
      <details id="issuer-profile"><summary>Issuer and certificate policy</summary>
      <p>Client authentication · RSA public key · 2,048 bits · up to 30 days. The caller must not send a private key.</p>
      <pre>${h(JSON.stringify(issuer.policies, null, 2))}</pre><details><summary>Public issuer certificate</summary><pre>${h(issuer.certificatePem)}</pre></details></details></section>
      <div class="metrics"><div class="metric"><span>Inventory records</span><strong>${counts.total}</strong></div>
      <div class="metric"><span>Active and in date</span><strong>${counts.active}</strong></div>
      <div class="metric"><span>Inactive or out of date</span><strong>${counts.inactive}</strong></div></div>
      <div class="bar"><h2>Public certificate inventory</h2><button id="refresh" class="secondary">Refresh</button></div>
      <p id="progress" role="status" aria-live="polite"></p>
      <section class="card"><div class="table-wrap" role="region" aria-label="Public certificate inventory" tabindex="0">
      <table><thead><tr><th>Owner</th><th>Status</th><th>Expires</th><th>Actions</th></tr></thead><tbody>${records.map(record => `<tr>
      <td><strong>${h(record.owner?.name)}</strong><br>${h(record.owner?.useCase)} · <code>${h(record.owner?.reference)}</code><br><code>${h(record.certificateId)}</code></td>
      <td><span class="badge ${isActive(record) ? 'active' : 'denied'}">${h(['issued', 'renewed'].includes(record.status) && !isActive(record) ? 'Out of date' : record.status)}</span></td>
      <td>${h(formatDate(record.notAfter))}</td><td><div class="actions"><button class="secondary" data-download="${h(record.certificateId)}">Public certificate</button>
      ${['issued', 'renewed'].includes(record.status) ? `<button class="danger" data-revoke="${h(record.certificateId)}">Revoke</button>` : ''}</div></td></tr>`).join('')}</tbody></table>
      </div>${records.length ? '' : '<p class="empty">No certificates yet. Submit a signing request below.</p>'}</section>
      <section class="card"><h2>Submit a signing request</h2><p>Create the key and CSR in the system that will use the certificate. Paste only the CSR here.</p>
      <form id="enroll-form"><div class="grid"><div><label for="owner-name">Made-up owner name</label><input id="owner-name" required maxlength="80" placeholder="Stock service">
      <label for="owner-reference">Owner reference</label><input id="owner-reference" required maxlength="120" placeholder="stock-service-01">
      <label for="use-case">Use case</label><select id="use-case"><option value="service">Service</option><option value="device">Device</option><option value="automation">Automation</option></select>
      <label for="subject">Subject</label><input id="subject" required value="CN=stock-service-01" maxlength="200">
      <label for="san">Subject alternative names</label><input id="san" required placeholder="URI:urn:demo:stock-service-01" aria-describedby="san-help"><p id="san-help" class="muted">Names carried inside the certificate. Separate names with commas. These names grant no permissions.</p></div>
      <div><label for="csr">Public signing request (PEM)</label><textarea id="csr" required rows="12" spellcheck="false" placeholder="-----BEGIN CERTIFICATE REQUEST-----"></textarea>
      <p class="muted">Fixed policy: ClientAuthentication, RSA 2048, 30 days, no private-key export by this service.</p>
      <button id="enroll" type="submit">Issue public certificate</button></div></div></form></section>
      <section class="card"><h2>Recent lifecycle activity</h2><ul class="timeline" id="events">${events.slice(0, 12).map(event =>
        `<li><strong>${h(event.eventType)} · ${h(event.detail)}</strong><small>${h(formatDate(event.timestamp))} · ${h(event.ownerReference)} · ${h(event.certificateId)}</small></li>`).join('') || '<li class="empty">No activity recorded yet.</li>'}</ul></section>`;
    doc.querySelector('#refresh').onclick = event => action(event.currentTarget, inventory);
    doc.querySelector('#enroll-form').onsubmit = event => {
      event.preventDefault();
      return action(doc.querySelector('#enroll'), async () => {
        await api('/v1/certificates/enroll/csr', {
          csrBase64: csrBase64(doc.querySelector('#csr').value),
          subject: doc.querySelector('#subject').value.trim(),
          san: doc.querySelector('#san').value.split(',').map(value => value.trim()).filter(Boolean),
          owner: { name: doc.querySelector('#owner-name').value.trim(), useCase: doc.querySelector('#use-case').value, reference: doc.querySelector('#owner-reference').value.trim() },
          policy: { template: 'ClientAuthentication', keyType: 'RSA', keyLength: 2048, validityDays: 30, exportablePrivateKey: false },
          metadata: { environment: 'azure-demo' }
        });
        await inventory();
      });
    };
    doc.querySelectorAll('[data-revoke]').forEach(button => {
      button.onclick = () => {
        if (!doc.defaultView.confirm('Revoke this public certificate? Applications that check inventory will stop accepting it.')) return;
        return action(button, async () => {
          await api(`/v1/certificates/${encodeURIComponent(button.dataset.revoke)}/revoke`, { reason: 'cessation_of_operation' });
          await inventory();
        });
      };
    });
    doc.querySelectorAll('[data-download]').forEach(button => {
      button.onclick = () => {
        const record = records.find(item => item.certificateId === button.dataset.download);
        const url = URL.createObjectURL(new Blob([record.certificatePem, '\n', record.chainPem || ''], { type: 'application/x-pem-file' }));
        const link = doc.createElement('a');
        link.href = url; link.download = `${record.certificateId}.pem`; link.click();
        URL.revokeObjectURL(url);
      };
    });
  }
  try {
    if (route === '/') await inventory();
    else if (route === '/status') {
      const health = await api('/health');
      content.innerHTML = `<p class="eyebrow">Service health</p><h1>Certificate service status</h1><section class="card"><p>Process: <strong>${h(health.status)}</strong>.</p><p>This check does not issue a certificate or prove that a consumer accepts one.</p></section>`;
    } else if (route === '/reference') {
      content.innerHTML = '<p class="eyebrow">Technical reference</p><h1>How this service is built</h1><section class="card"><p>Read the certificate boundary, source excerpts, and current limits.</p><ul><li><a href="/reference/docs/index.html">All documentation</a></li><li><a href="/reference/docs/architecture/diagram.html">System diagrams</a></li><li><a href="/reference/docs/code-tour.html">Code tour</a></li><li><a href="/reference/docs/api/authentication-stack.html">API inventory</a></li></ul></section>';
    } else if (route === '/about') {
      content.innerHTML = `<p class="eyebrow">How it works</p><h1>Sign the public half. Keep the private half.</h1><section class="card"><ol>
      <li>The owner creates a private key and a public signing request.</li><li>The certificate service checks the request and its policy.</li><li>The authority signs a public certificate. The owner joins it to the private key.</li><li>The service keeps public inventory and a history of changes. It never keeps the owner's private key.</li></ol>
      <p>A certificate does not grant application access by itself. Each consumer decides which owners and certificates it accepts.</p>
      <h2 id="privacy">Privacy</h2><p>Use made-up names only. Public certificates, owner labels, and lifecycle events are stored. A host-only cookie keeps this site signed in. Your browser saves your theme choice.</p>
      <h2 id="terms">Terms of use</h2><p>For demo purposes only. This is not a production certificate service. Do not connect real equipment.</p></section>`;
    } else throw new Error('This page is not part of the certificate service. Use the main navigation.');
  } catch (exception) {
    fail(exception);
    content.innerHTML = '<section class="card"><h1>Could not load this view</h1><p>Check service health or sign in again, then reload.</p><a href="/status">Service health</a></section>';
  } finally { content.setAttribute('aria-busy', 'false'); }
  await loadBuild(doc);
}
if (typeof document !== 'undefined') start();
