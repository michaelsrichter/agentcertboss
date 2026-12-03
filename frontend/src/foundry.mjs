export async function showFoundry(doc, { api, escapeHtml: h, formatDate }) {
  const content = doc.querySelector('#content');
  const error = doc.querySelector('#error');
  let selected = '';
  let state;
  let records;
  const usable = credential => ['issued', 'renewed'].includes(credential.record?.status) &&
    new Date(credential.record.notAfter).valueOf() > Date.now();
  const verified = credential => credential.registration === 'verified' && usable(credential);
  const run = async (button, message, work) => {
    error.hidden = true;
    button.disabled = true;
    doc.querySelector('#foundry-progress').textContent = message;
    try { await work(); }
    catch (exception) {
      error.textContent = exception.message; error.hidden = false;
      if (button.id === 'foundry-call') doc.querySelector('#foundry-result').innerHTML =
        '<p class="empty">No result returned for this attempt. Read the error above, then retry. No successful authentication is assumed.</p>';
    }
    finally {
      button.disabled = false;
      const progress = doc.querySelector('#foundry-progress');
      if (progress) progress.textContent = '';
    }
  };
  async function load() {
    [state, records] = await Promise.all([api('/v1/foundry/status'), api('/v1/certificates')]);
    const credentials = state.credentials.map(c => ({ ...c, record: records.find(r => r.certificateId === c.certificateId) }));
    if (!credentials.some(c => c.certificateId === selected)) selected = credentials.findLast(verified)?.certificateId ||
      credentials.findLast(usable)?.certificateId || '';
    const current = credentials.find(c => c.certificateId === selected);
    const active = current && usable(current);
    const signer = credentials.findLast(c => c.certificateId !== selected && verified(c));
    doc.documentElement.dataset.workspace = 'agent';
    content.innerHTML = `<section class="workspace-hero agent-hero"><div><p class="eyebrow">02 / Agent workspace · Microsoft Foundry + Entra ID</p>
      <h1>One agent. One key.<br>Two ways to prove it.</h1>
      <p class="intro">See how an agent gets a certificate and uses it to ask for access. Compare a signed access token with a secure connection that checks certificates.</p></div>
      <a class="button-link secondary-link" href="/">Back to PKI console <span aria-hidden="true">&nearr;</span></a></section>
      <aside class="boundary-notice"><strong>Real agent runtime · mock PKI administration</strong><p>Public key infrastructure (PKI) is the system used to issue and check certificates. This console is a mock, but its demo certificate authority (CA) really signs public certificates.
      The model receives safe tool results, never certificates, private keys or tokens. No real equipment is controlled.</p><details><summary>What is not connected?</summary><p>No live EJBCA certificate service is connected. There is no Online Certificate Status Protocol (OCSP) service or certificate revocation list (CRL) to check revoked certificates. There is no hardware security module (HSM) to protect keys in dedicated hardware. This demo checks its local certificate records instead.</p></details></aside>
      ${state.registrationBlocker === 'untrusted-issuer' ? '<section class="card" role="status"><h2>Organization policy blocks this certificate</h2><p>The organization does not trust the issuer. The certificate is <strong>not registered</strong> on the parent blueprint. A run may show access denied, not successful certificate-backed access.</p><p>An operator must resolve issuer trust. This page cannot change that policy. <a href="/reference/docs/operations/known-issues.html">Read the blocker and recovery steps</a>.</p></section>' : ''}
      <section class="card lifecycle-map"><div class="bar section-heading"><div><p class="eyebrow">Get the certificate · associate it · use it</p><h2>How the runtime gets its credential</h2></div><span class="badge">Explanation · not observed progress</span></div>
      <ol class="journey agent-journey">
      <li><strong>Generate key + request</strong><p>The runtime, the server code that runs the tool, creates a private key and a certificate signing request (CSR). Only the public key goes to the CA.</p></li>
      <li><strong>Issue public certificate</strong><p>The mock PKI's real demo CA signs a PUBLIC certificate. The private key never leaves the runtime.</p></li>
      <li><strong>Store encrypted PFX</strong><p>The runtime stores the key and certificate in an encrypted Personal Information Exchange (PFX) file, a protected certificate bundle.</p></li>
      <li><strong>Register on parent</strong><p>Microsoft Graph, the service used to manage directory records, registers the public certificate on the parent <code>agentIdentityBlueprint</code>, not on the child.</p></li>
      <li><strong>Check new access tokens</strong><p>The runtime requests new Entra tokens, signed proofs of access. It checks the child token at the application programming interface (API) before marking registration as verified.</p></li>
      <li><strong>Run Foundry tool</strong><p>The Foundry agent requests the tool. Runtime code uses the same private key for Flow A and Flow B below.</p></li></ol></section>
      <section class="card association-card"><p class="eyebrow">Where the certificate belongs</p><h2>Parent credential ≠ child identity</h2><p>The parent blueprint holds the certificate used to prove identity. The child Agent ID names the agent asking to use the maintenance tool.</p>
      <div class="association-map"><div><span class="badge">Parent Agent Blueprint</span><p>Holds the registered <strong>public certificate</strong>.</p></div><span class="association-arrow" aria-hidden="true">&rarr;</span><div><span class="badge">Distinct child Agent ID</span><p>Has the <code>Maintenance.Execute</code> role.</p></div></div>
      <p>A successful access check links this certificate to the child. A subject alternative name (SAN), a name inside the certificate, grants no access by itself. Neither do labels saved with the certificate.</p>
      <details><summary>Actual IDs, registration and fingerprint</summary><div class="table-wrap"><table><tbody>
      <tr><th>Foundry agent</th><td><code>${h(state.agentName)} : ${h(state.agentVersion)}</code></td></tr>
      <tr><th>Child Entra Agent ID</th><td><code>${h(state.agentIdentityId)}</code></td></tr>
      <tr><th>Parent blueprint client ID</th><td><code>${h(state.agentIdentityBlueprintId)}</code></td></tr>
      <tr><th>Selected certificate ID</th><td><code>${h(current?.certificateId || 'No credential selected')}</code></td></tr>
      <tr><th>Graph credential key ID</th><td><code>${h(current?.graphKeyId || 'Not enrolled')}</code><br>An ID alone is not proof of registration.</td></tr>
      <tr><th>Registration state</th><td>${h(current?.registration || 'Not selected')}</td></tr>
      <tr><th>SHA-256 certificate fingerprint</th><td><code>${h(current?.record?.thumbprintSha256 || 'Not selected')}</code><br>A fingerprint is a value used to identify this exact certificate. SHA-256 is the method used to calculate it.</td></tr>
      <tr><th>Certificate expires</th><td>${h(current?.record ? formatDate(current.record.notAfter) : 'Not selected')}</td></tr>
      </tbody></table></div></details></section>
      <section aria-labelledby="flows-title"><div class="bar"><div><p class="eyebrow">What the diagram explains</p><h2 id="flows-title">Same private key. Different proof.</h2></div><span class="badge">Design explanation · not a run result</span></div>
      <div class="grid auth-flows"><article class="card flow-card flow-a"><span class="flow-label">FLOW A / TOKEN</span><h3>Sign an assertion → get a token</h3>
      <ol><li>The private key signs an assertion, a short-lived proof.</li><li>Entra issues a first token, T1, using the parent blueprint and <code>fmi_path</code>, which identifies the child.</li><li>T1 is exchanged for T2, the child's access token.</li><li>The API checks this bearer token, which the caller presents as proof of access. It also checks the <code>Maintenance.Execute</code> permission.</li></ol>
      <p class="flow-footnote">The token does not contain the private key.</p></article>
      <article class="card flow-card flow-b"><span class="flow-label">FLOW B / MUTUAL TLS</span><h3>Prove key possession → open a connection</h3>
      <ol><li>The same private key proves ownership when the secure connection starts. This setup step is called a handshake.</li><li>The server checks the certificate's trusted issuers and valid dates.</li><li>The API checks local active records and the verified link to the Agent ID.</li><li>The API allows or denies this separate request.</li></ol>
      <p class="flow-footnote">Transport Layer Security (TLS) protects a connection. Mutual TLS (mTLS) checks certificates on both sides. Here it uses loopback, a connection inside this server, not the public App Service entry point.</p></article></div></section>
      <aside class="identity-note"><strong>Managed identity has a different job.</strong> This Azure-managed identity lets the server call Foundry and manage Graph credentials without storing an Azure password.
      It does NOT supply the child workload token. This demo does not replace Azure managed identity's internal credentials.</aside>
      <div class="grid"><section class="card"><h2>Run the Foundry agent</h2>
      <p>The certificate's public half must be registered on the <strong>parent blueprint</strong>. Its private half stays encrypted on this server, not in the model or your browser.</p>
      ${!credentials.some(verified) ? '<p class="credential-warning" role="status">No verified certificate is active and within its valid dates. Verify a pending key that is still active, or ask the operator to recover access. Recovery creates a pending key. The operator must register it with Graph and verify it before it can be used.</p>' : ''}
      <label for="foundry-certificate">Agent credential</label><select id="foundry-certificate">${!selected ? `<option value="">${credentials.length ? 'Select a credential to inspect or test denial' : 'No Foundry credential provisioned'}</option>` : ''}${credentials.map(c =>
        `<option value="${h(c.certificateId)}"${c.certificateId === selected ? ' selected' : ''}>${h(c.certificateId.slice(-12))} - ${h(c.record?.status)}${usable(c) ? '' : ' / expired or inactive'} / ${h(c.registration)}</option>`).join('')}</select>
      <p class="muted">Expired and retired keys remain selectable for denial tests. Only verified, active, unexpired keys can rotate or sign registration changes.</p>
      <label for="foundry-asset">Synthetic device ID</label><input id="foundry-asset" value="P-103" maxlength="10">
      <div class="actions"><button id="foundry-call"${current && state.enabled ? '' : ' disabled'}>Run Foundry check</button>
      <button id="foundry-refresh" class="secondary">Refresh</button></div>
      <p id="foundry-progress" role="status" aria-live="polite"></p>
      <p class="muted">Paid checks this UTC month: ${h(state.monthlyCallAttempts ?? 'Unavailable')} / ${h(state.monthlyCallLimit ?? 'Unavailable')}. UTC means Coordinated Universal Time, the time standard used for this monthly count. The demo allows 1,000 attempts per month. Failed attempts count too. Managing certificates does not call the model.</p>
      <details><summary>Certificate lifecycle controls</summary><p>An operator must register the first public key. After that, the server can register replacements and remove old keys through Graph's supported PATCH update. Overlap means both keys work while you switch.</p><p>The server's managed identity has permission to manage credentials. Before each update, this app also requires a new token obtained with a working certificate. The Graph permission covers the whole tenant, or organization directory, not just this blueprint. This page grants no permissions.</p><p>Retry the exact pending key instead of creating another. Use one controller at a time, and do not edit credentials in the portal during an update. No background job replaces expiring certificates. <a href="/reference/docs/operations/known-issues.html">Verified evidence and limits</a> &middot; <a href="/reference/docs/operations/deploy.html">Lifecycle steps and rollback</a>.</p>
      <div class="actions">${!credentials.length ? `<button id="foundry-enroll" class="secondary"${state.enabled ? '' : ' disabled'}>Create bootstrap certificate</button>` : ''}
      <button id="foundry-verify" class="secondary"${active ? '' : ' disabled'}>Verify registration</button>
      <button id="foundry-rotate" class="secondary"${active && current?.registration === 'verified' ? '' : ' disabled'}>Rotate selected</button>
      <button id="foundry-register" class="secondary"${active && current?.registration === 'pending-registration' && signer ? '' : ' disabled'}>Retry registration</button>
      <button id="foundry-retire" class="danger"${current && current.registration !== 'removed' && signer ? '' : ' disabled'}>Retire selected</button></div>
      <p>Rotation leaves the old key active. Verify the new key before retiring the old one. Retirement stops local mTLS at once. Graph removal and denial of new token requests can take time to reach all identity servers. Existing tokens can work until they expire.</p></details></section>
      <section class="card evidence-panel"><p class="eyebrow">Observed run results · separate from the diagram</p><h2>What actually happened?</h2>
      <div id="foundry-result" aria-live="polite"><p class="empty">Run a check to see a new result. Each check calls the configured Foundry agent twice. Azure charges for the pieces of text, called model tokens, that it reads and writes. These are not access tokens.</p></div></section></div>
      <section class="card"><details class="technical-connection"><summary>Technical connection details</summary>
      <div class="table-wrap"><table><tbody>
      <tr><th>Integration</th><td>${state.enabled ? 'Configured; run a check for live proof' : 'Not configured'}</td></tr>
      <tr><th>Foundry project endpoint</th><td><code>${h(state.projectEndpoint || 'Not configured')}</code></td></tr>
      <tr><th>Foundry agent</th><td><code>${h(state.agentName)} : ${h(state.agentVersion)}</code></td></tr>
      <tr><th>API token audience</th><td><code>${h(state.apiAudience)}</code></td></tr>
      </tbody></table></div><p>Foundry calls use the web app's managed identity. The maintenance tool separately authenticates the <strong>agent</strong> through its blueprint certificate. These are not the same identity.</p>
      <p><a href="/reference/docs/architecture/diagram.html">Color architecture diagrams</a> &middot;
      <a href="/reference/docs/cost/README.html">What this costs</a></p></details></section>
      <aside class="reference-strip"><strong>See the actual implementation</strong><a href="/reference/docs/code-tour.html">Code walkthrough &rarr;</a><a href="/reference/docs/api/authentication-stack.html">APIs and software libraries &rarr;</a><a href="/monitor">Request logs: what is saved and excluded &rarr;</a></aside>`;
    doc.querySelector('#foundry-certificate').onchange = async event => { selected = event.target.value; await load(); };
    doc.querySelector('#foundry-refresh').onclick = e => run(e.currentTarget, 'Reading live configuration...', load);
    const enroll = doc.querySelector('#foundry-enroll');
    if (enroll) enroll.onclick = e => run(e.currentTarget, 'Generating an encrypted runtime key...', async () => {
      const result = await api('/v1/foundry/enroll', {}); selected = result.certificate.certificateId; await load();
    });
    doc.querySelector('#foundry-verify').onclick = e => run(e.currentTarget, 'Requesting a fresh Agent ID token and validating it at the API...', async () => {
      await api(`/v1/foundry/${encodeURIComponent(selected)}/verify`, {}); await load();
    });
    doc.querySelector('#foundry-rotate').onclick = e => run(e.currentTarget, 'Issuing and registering a replacement key with Graph...', async () => {
      const result = await api(`/v1/foundry/${encodeURIComponent(selected)}/renew`, {}); selected = result.certificate.certificateId; await load();
    });
    doc.querySelector('#foundry-register').onclick = e => run(e.currentTarget, 'Registering the existing pending key with credential-only Graph authorization...', async () => {
      await api(`/v1/foundry/${encodeURIComponent(selected)}/register`, { signerCertificateId: signer.certificateId }); await load();
    });
    doc.querySelector('#foundry-retire').onclick = e => {
      if (!doc.defaultView.confirm('Retire this certificate and remove its public credential from the agent blueprint?')) return;
      return run(e.currentTarget, 'Stopping local access and removing the Graph credential...', async () => {
        await api(`/v1/certificates/${encodeURIComponent(selected)}/revoke`, { reason: 'test_cleanup' }); await load();
      });
    };
    doc.querySelector('#foundry-call').onclick = e => run(e.currentTarget, 'Foundry is requesting the tool, authenticating twice, and writing its answer...', async () => {
      doc.querySelector('#foundry-result').innerHTML = '<p class="empty" role="status">Waiting for the Foundry response. No authentication result has returned for this attempt.</p>';
      const result = await api('/v1/foundry/call', { certificateId: selected, assetId: doc.querySelector('#foundry-asset').value });
      const token = result.tool?.token;
      const mtls = result.tool?.mtls;
      const allowed = token?.statusCode === 200 && mtls?.statusCode === 200;
      const evidence = (flow, title, outcome) => `<article class="flow-evidence" id="${flow}-result"><h3>${title}</h3>
        <span class="badge ${outcome?.statusCode === 200 ? 'active' : 'denied'}">${outcome?.statusCode === 200 ? 'Allowed' : outcome?.statusCode === 0 ? 'Transport failed · no HTTP response' : outcome?.statusCode ? 'Denied / failed' : 'No evidence returned'}${outcome?.statusCode ? ` · HTTP ${h(outcome.statusCode)}` : ''}</span>
        ${outcome?.stage ? `<p>${h(outcome.stage)}</p>` : ''}</article>`;
      doc.querySelector('#foundry-result').innerHTML = `<div class="result${allowed ? '' : ' denied'}"><h3>${allowed ? 'Both authentication paths allowed' : 'An authentication path denied access or failed'}</h3>
        <p>${allowed ? 'Each call returned HTTP 200.' : 'At least one call failed, was denied, or returned no evidence.'} One success does not prove the other.</p></div>
        <div class="flow-evidence-grid">${evidence('flow-a', 'Flow A · bearer token API', token)}${evidence('flow-b', 'Flow B · mutual TLS API', mtls)}</div>
        <p class="muted">Response received ${h(formatDate(new Date().toISOString()))}. These results describe this attempt, not future access.</p>
        ${typeof result.tool?.monitoring?.traceId === 'string' ? `<p>Trace ID: <code>${h(result.tool.monitoring.traceId)}</code>. This code links the steps of this run. <a href="/monitor">Check request logs</a>. A trace ID alone does not prove that Azure Monitor stored the record.</p>` : ''}
        <h3>Foundry agent answer</h3><p class="model-answer">${h(result.answer)}</p>
        <details><summary>Safe technical evidence</summary><p>Response ID: <code>${h(result.responseId)}</code></p>
        <p>Tool call: <code>${h(result.toolCallId)}</code></p><pre>${h(JSON.stringify(result.tool, null, 2))}</pre>
        <h4>Measured model usage</h4><pre>${h(JSON.stringify(result.usage, null, 2))}</pre></details>`;
    });
  }
  await load();
}
