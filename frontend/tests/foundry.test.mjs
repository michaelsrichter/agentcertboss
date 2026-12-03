import { test } from 'node:test';
import assert from 'node:assert/strict';
import { JSDOM } from 'jsdom';
import { showFoundry } from '../src/foundry.mjs';
import { escapeHtml, formatDate } from '../src/app.mjs';

function fixture({ empty = false, enabled = true } = {}) {
  const dom = new JSDOM('<div id="error" hidden></div><main id="content"></main>', { url: 'https://demo.invalid/foundry' });
  dom.window.confirm = () => true;
  const certificate = id => ({
    certificateId: id, status: 'issued', thumbprintSha256: '<untrusted>',
    notAfter: '2099-11-20T00:00:00Z'
  });
  const record = certificate('cert_first');
  const credential = { certificateId: record.certificateId, graphKeyId: 'key-first', registration: 'pending-registration' };
  const state = { enabled, agentName: 'real-agent', agentVersion: '2',
    projectEndpoint: 'https://example.services.ai.azure.com/api/projects/certboss',
    agentIdentityId: 'agent-id', agentIdentityBlueprintId: 'blueprint-id',
    apiAudience: 'audience', registrationBlocker: 'untrusted-issuer', credentials: empty ? [] : [credential] };
  const records = empty ? [] : [record];
  const result = { answer: '<script>untrusted model text</script>', responseId: 'response-live', toolCallId: 'call-live',
    tool: { token: { statusCode: 400, stage: 'entra-token-endpoint; maintenance API not called' },
      mtls: { statusCode: 403 } }, usage: { input: 123 } };
  const requests = [];
  let failure;
  const api = async (url, body) => {
    requests.push({ url, body });
    if (failure) throw failure;
    if (url === '/v1/foundry/status') return state;
    if (url === '/v1/certificates') return records;
    if (url === '/v1/foundry/call') return result;
    if (url === '/v1/foundry/enroll') {
      records.push(record); state.credentials.push(credential); return { certificate: record };
    }
    if (url.endsWith('/renew')) {
      const replacement = certificate('cert_second');
      records.push(replacement);
      state.credentials.push({ certificateId: replacement.certificateId, graphKeyId: 'key-second', registration: 'registered-awaiting-verification' });
      return { certificate: replacement };
    }
    if (url.endsWith('/verify')) {
      state.credentials.find(c => url.includes(c.certificateId)).registration = 'verified'; return { verified: true };
    }
    if (url.endsWith('/register')) {
      state.credentials.find(c => url.includes(c.certificateId)).registration = 'registered-awaiting-verification';
      return { registered: true };
    }
    if (url.endsWith('/revoke')) {
      const item = state.credentials.find(c => url.includes(c.certificateId));
      item.registration = 'removed'; records.find(r => r.certificateId === item.certificateId).status = 'retired';
      return { retired: true };
    }
    throw Error(`Unexpected API ${url}`);
  };
  return { dom, doc: dom.window.document, state, records, result, requests,
    fail(error) { failure = error; }, services: { api, escapeHtml, formatDate } };
}
const click = async (doc, id) => {
  const button = doc.querySelector(id);
  await button.onclick({ currentTarget: button });
};

test('Foundry view shows real identity evidence, persistent policy blocker and actual denial stage', async () => {
  const f = fixture();
  await showFoundry(f.doc, f.services);
  assert.match(f.doc.body.textContent, /not registered/);
  assert.match(f.doc.body.textContent, /agent-id/);
  assert.equal(f.doc.querySelector('untrusted'), null);
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#foundry-result').textContent, /authentication path denied/);
  assert.match(f.doc.querySelector('#foundry-result').textContent, /maintenance API not called/);
  assert.equal(f.doc.querySelector('#foundry-result script'), null);
  f.result.tool.token.statusCode = 200; f.result.tool.mtls.statusCode = 200;
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#foundry-result').textContent, /Both authentication paths allowed/);
});
test('Foundry lifecycle controls verify, rotate, select, retire and expose operation failures', async () => {
  const f = fixture();
  await showFoundry(f.doc, f.services);
  await click(f.doc, '#foundry-verify');
  await click(f.doc, '#foundry-rotate');
  assert.equal(f.doc.querySelector('#foundry-certificate').value, 'cert_second');
  await click(f.doc, '#foundry-verify');
  await f.doc.querySelector('#foundry-certificate').onchange({ target: { value: 'cert_first' } });
  f.dom.window.confirm = () => false;
  const count = f.requests.length;
  await click(f.doc, '#foundry-retire'); assert.equal(f.requests.length, count);
  f.dom.window.confirm = () => true;
  await click(f.doc, '#foundry-retire');
  assert.equal(f.state.credentials[0].registration, 'removed');
  await click(f.doc, '#foundry-refresh');
  f.fail(Error('Graph operation failed'));
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#error').textContent, /Graph operation failed/);
  assert.equal(f.doc.querySelector('#foundry-call').disabled, false);
  assert.match(f.doc.querySelector('#foundry-result').textContent, /No result returned for this attempt/);
});
test('Foundry bootstrap and disabled empty states do not invent credentials', async () => {
  const f = fixture({ empty: true });
  await showFoundry(f.doc, f.services);
  assert.equal(f.doc.querySelector('#foundry-call').disabled, true);
  await click(f.doc, '#foundry-enroll');
  assert.equal(f.doc.querySelector('#foundry-certificate').value, 'cert_first');
  const disabled = fixture({ empty: true, enabled: false });
  disabled.state.registrationBlocker = '';
  await showFoundry(disabled.doc, disabled.services);
  assert.equal(disabled.doc.querySelector('#foundry-enroll').disabled, true);
  assert.match(disabled.doc.body.textContent, /Not configured/);
});
test('Registration retry reuses the pending key with a different verified signer', async () => {
  const f = fixture();
  await showFoundry(f.doc, f.services);
  assert.equal(f.doc.querySelector('#foundry-register').disabled, true);
  assert.equal(f.doc.querySelector('#foundry-retire').disabled, true);
  await click(f.doc, '#foundry-verify');
  await click(f.doc, '#foundry-rotate');
  f.state.credentials[1].registration = 'pending-registration';
  await click(f.doc, '#foundry-refresh');
  assert.equal(f.doc.querySelector('#foundry-register').disabled, false);
  await click(f.doc, '#foundry-register');
  assert.deepEqual(f.requests.find(r => r.url.endsWith('/register')), {
    url: '/v1/foundry/cert_second/register', body: { signerCertificateId: 'cert_first' }
  });
  assert.equal(f.state.credentials.length, 2);
  assert.equal(f.doc.querySelector('#foundry-register').disabled, true);
  f.state.credentials[1].registration = 'pending-registration';
  await showFoundry(f.doc, f.services);
  assert.equal(f.doc.querySelector('#foundry-certificate').value, 'cert_first');
});
test('agent workspace separates explanatory lifecycle and identity mapping from observed results', async () => {
  const f = fixture();
  await showFoundry(f.doc, f.services);
  assert.equal(f.doc.documentElement.dataset.workspace, 'agent');
  assert.match(f.doc.querySelector('h1').textContent, /Two ways to prove it/);
  assert.equal(f.doc.querySelectorAll('.agent-journey li').length, 6);
  assert.match(f.doc.querySelector('.lifecycle-map').textContent, /Explanation · not observed progress/);
  assert.match(f.doc.querySelector('.association-card').textContent, /Parent credential ≠ child identity/);
  assert.match(f.doc.querySelector('.association-card').textContent, /blueprint-id/);
  assert.match(f.doc.querySelector('.association-card').textContent, /<untrusted>/);
  assert.match(f.doc.querySelector('.flow-a').textContent, /fmi_path/);
  assert.match(f.doc.querySelector('.flow-b').textContent, /loopback, a connection inside this server, not the public App Service entry point/);
  assert.match(f.doc.querySelector('#foundry-result').textContent, /Run a check to see a new result/);
  assert.equal(f.doc.querySelector('#flow-a-result'), null);
  assert.ok(f.doc.querySelector('.reference-strip a[href="/reference/docs/api/authentication-stack.html"]'));
  assert.equal(f.requests.length, 2);
});
test('flow evidence reports success and failure independently, including missing evidence', async () => {
  const f = fixture();
  await showFoundry(f.doc, f.services);
  f.result.tool.mtls.statusCode = 200;
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#flow-a-result .badge').textContent, /Denied \/ failed · HTTP 400/);
  assert.match(f.doc.querySelector('#flow-b-result .badge').textContent, /Allowed · HTTP 200/);
  f.result.tool.token.statusCode = 200;
  f.result.tool.mtls.statusCode = 403;
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#flow-a-result .badge').textContent, /Allowed · HTTP 200/);
  assert.match(f.doc.querySelector('#flow-b-result .badge').textContent, /Denied \/ failed · HTTP 403/);
  f.result.tool.mtls = { statusCode: 0, stage: 'mtls-handshake-or-transport; no HTTP response' };
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#flow-a-result .badge').textContent, /Allowed · HTTP 200/);
  assert.match(f.doc.querySelector('#flow-b-result .badge').textContent, /Transport failed · no HTTP response/);
  assert.match(f.doc.querySelector('#flow-b-result').textContent, /mtls-handshake-or-transport/);
  assert.doesNotMatch(f.doc.querySelector('#foundry-result').textContent, /HTTP 0|Both authentication paths allowed/);
  delete f.result.tool.mtls;
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#flow-b-result .badge').textContent, /No evidence returned/);
  delete f.result.tool;
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#flow-a-result .badge').textContent, /No evidence returned/);
});
test('safe trace ID links to request logs without claiming cloud delivery', async () => {
  const f = fixture();
  f.result.tool.monitoring = { traceId: '<safe-trace>' };
  await showFoundry(f.doc, f.services);
  await click(f.doc, '#foundry-call');
  assert.match(f.doc.querySelector('#foundry-result').textContent, /Trace ID: <safe-trace>/);
  assert.match(f.doc.querySelector('#foundry-result').textContent, /does not prove that Azure Monitor stored/);
  assert.ok(f.doc.querySelector('#foundry-result a[href="/monitor"]'));
  assert.equal(f.doc.querySelector('#foundry-result safe-trace'), null);
});
test('expired verified keys are not defaults, rotation candidates or registration signers', async () => {
  const f = fixture();
  f.state.credentials[0].registration = 'verified';
  f.records.push({ ...f.records[0], certificateId: 'expired', notAfter: '2020-01-01' });
  f.state.credentials.push({ certificateId: 'expired', registration: 'verified' });
  await showFoundry(f.doc, f.services);
  assert.equal(f.doc.querySelector('#foundry-certificate').value, 'cert_first');
  await f.doc.querySelector('#foundry-certificate').onchange({ target: { value: 'expired' } });
  assert.equal(f.doc.querySelector('#foundry-call').disabled, false);
  assert.equal(f.doc.querySelector('#foundry-rotate').disabled, true);
  assert.equal(f.doc.querySelector('#foundry-verify').disabled, true);
  f.state.credentials[0].registration = 'pending-registration';
  await f.doc.querySelector('#foundry-certificate').onchange({ target: { value: 'cert_first' } });
  assert.equal(f.doc.querySelector('#foundry-register').disabled, true);
  assert.equal(f.doc.querySelector('#foundry-retire').disabled, true);
  f.records[0].notAfter = '2020-01-01';
  await showFoundry(f.doc, f.services);
  assert.equal(f.doc.querySelector('#foundry-certificate').value, '');
  assert.equal(f.doc.querySelector('#foundry-call').disabled, true);
  assert.equal(f.doc.querySelector('#foundry-enroll'), null);
  assert.match(f.doc.querySelector('.credential-warning').textContent, /operator to recover access/);
  assert.equal(f.doc.querySelectorAll('#foundry-certificate option').length, 3);
  await f.doc.querySelector('#foundry-certificate').onchange({ target: { value: 'expired' } });
  assert.equal(f.doc.querySelector('#foundry-call').disabled, false);
  f.records[0].notAfter = 'invalid';
  await showFoundry(f.doc, f.services);
  assert.equal(f.doc.querySelector('#foundry-certificate').value, '');
});
