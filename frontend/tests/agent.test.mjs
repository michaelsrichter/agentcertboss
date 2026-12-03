import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { JSDOM } from 'jsdom';
import { start, renderResult, traceEvidence, safeHttps } from '../agent/app.mjs';

const html = await readFile(new URL('../agent/index.html', import.meta.url), 'utf8');
const credential = (id = 'cert-current', registration = 'verified', status = 'issued', notAfter = '2099-01-01') => ({
  certificateId: id, graphKeyId: `graph-${id}`, registration,
  record: { certificateId: id, owner: { name: 'certificate-agent', useCase: 'automation', reference: 'maintenance-workload' }, status, notAfter, thumbprintSha256: 'ABCD' }
});
const state = changes => ({
  enabled: true, hostingStatus: 'active', hostingMode: 'foundry-hosted-agent-framework',
  projectEndpoint: 'https://project.invalid', agentName: 'maintenance', agentVersion: '1',
  agentIdentityId: 'chosen-child', agentIdentityBlueprintId: 'chosen-user-owned-parent',
  pkiUrl: 'https://pki.invalid', monthlyCallLimit: 1000, monthlyCallAttempts: 7,
  credentials: [credential()], ...changes
});
const flowResult = (statusCode = 200) => ({ statusCode, stage: 'remote-maintenance-api', traceId: 'a'.repeat(32), spanId: 'b'.repeat(16), azureMonitorUrl: 'https://portal.azure.com/#blade/trace?q=a&x=b' });
const result = () => ({ answer: '<img src=x onerror=alert(1)>Model explanation', tool: {
  certificateId: 'cert-current', agentIdentityId: 'chosen-child', blueprintId: 'chosen-user-owned-parent',
  token: flowResult(), mtls: flowResult(), monitoring: flowResult(), simulatedMaintenanceData: true
}, runtime: { hostingMode: 'foundry-hosted-agent-framework' }, usage: { inputTokens: 12 } });
function setup(route = '/', status = state(), overrides = {}) {
  const dom = new JSDOM(html, { url: `http://localhost${route}` });
  dom.window.confirm = () => true;
  const requests = [];
  const replies = {
    '/v1/agent/status': status, '/v1/agent/run': result(),
    '/v1/agent/enroll': { certificate: { certificateId: 'new-cert' } },
    '/health': { status: 'ok' },
    '/v1/monitor/status': { enabled: false, savedFields: ['traceId'], excluded: ['private keys'], recentLocalEvents: [] },
    '/build.json': { revision: 'local', message: 'dev', builtAt: '2026-12-03' },
    ...overrides
  };
  for (const item of status.credentials || [])
    for (const action of ['register', 'verify', 'renew', 'retire']) replies[`/v1/agent/${item.certificateId}/${action}`] = {};
  globalThis.fetch = async (url, options) => {
    requests.push({ url, options });
    if (replies[url] instanceof Error) throw replies[url];
    if (!(url in replies)) throw new Error(`Unexpected request: ${url}`);
    return { ok: true, json: async () => replies[url] };
  };
  return { doc: dom.window.document, dom, requests, replies };
}
const click = async (doc, selector) => {
  const button = doc.querySelector(selector);
  await button.onclick({ currentTarget: button });
};
async function select(doc, id) {
  await doc.querySelector('#agent-certificate').onchange({ target: { value: id } });
}
test('agent app has its own brand and only reads the hosted status contract', async () => {
  const { doc, requests } = setup();
  await start(doc);
  assert.match(doc.title, /Certificate Agent Lab/);
  assert.equal(doc.querySelector('header .brand').textContent.includes('Agent Cert Boss'), false);
  assert.deepEqual(requests.map(request => request.url), ['/v1/agent/status', '/build.json']);
  assert.equal(doc.querySelector('.workspace-hero a').href, 'https://pki.invalid/');
  assert.equal(doc.querySelectorAll('.agent-journey li').length, 8);
  assert.match(doc.querySelector('.identity-note').textContent, /not exported or replaced/);
  assert.match(doc.querySelector('.hosting-state').textContent, /Active/);
  assert.match(doc.querySelector('.milestones').textContent, /run a flow above/);
  assert.equal(doc.querySelector('#agent-certificate').value, 'cert-current');
  assert.equal(doc.querySelector('#agent-enroll').disabled, true);
});
test('both flows show independent real outcomes, safe direct links, and separate escaped model prose', async () => {
  const { doc, replies, requests } = setup();
  await start(doc);
  await click(doc, '[data-run="both"]');
  assert.deepEqual(JSON.parse(requests.find(request => request.url === '/v1/agent/run').options.body), { certificateId: 'cert-current', assetId: 'P-103', flow: 'both' });
  assert.match(doc.querySelector('#flow-a-result').textContent, /Allowed · HTTP 200/);
  assert.match(doc.querySelector('#flow-b-result').textContent, /Allowed · HTTP 200/);
  for (const [selector, label] of [['#flow-a-result a', 'Open Flow A in Azure Monitor'], ['#flow-b-result a', 'Open Flow B in Azure Monitor']]) {
    const link = doc.querySelector(selector);
    assert.equal(link.textContent, label);
    assert.equal(link.target, '_blank');
    assert.equal(link.rel, 'noopener noreferrer');
    assert.match(link.getAttribute('href'), /x=b/);
  }
  assert.match(doc.querySelector('.trace-help').textContent, /sign-in and workspace permissions/);
  assert.match(doc.querySelector('.trace-help').textContent, /trace ID alone does not prove/);
  assert.match(doc.querySelector('.model-answer').textContent, /<img/);
  assert.equal(doc.querySelector('#agent-result img'), null);
  replies['/v1/agent/run'] = { ...result(), tool: { token: flowResult(401), mtls: flowResult(0) } };
  await click(doc, '[data-run="both"]');
  assert.match(doc.querySelector('#flow-a-result').textContent, /HTTP 401/);
  assert.match(doc.querySelector('#flow-b-result').textContent, /no HTTP response/);
  assert.doesNotMatch(doc.querySelector('#agent-result').textContent, /HTTP 0|Both.*allowed/);
  await click(doc, '#clear-result');
  assert.match(doc.querySelector('#agent-result').textContent, /does not delete certificates or cloud logs/);
});
test('independent buttons send correct selection and skipped flow has no invented trace', async () => {
  const { doc, replies, requests } = setup();
  await start(doc);
  replies['/v1/agent/run'] = { ...result(), tool: { token: flowResult(), mtls: null } };
  await click(doc, '[data-run="token"]');
  assert.match(doc.querySelector('#flow-b-result').textContent, /Not run/);
  assert.equal(doc.querySelector('#flow-b-result a'), null);
  replies['/v1/agent/run'] = { ...result(), tool: { token: null, mtls: flowResult() } };
  await click(doc, '[data-run="mtls"]');
  assert.match(doc.querySelector('#flow-a-result').textContent, /Not run/);
  assert.deepEqual(requests.filter(request => request.url === '/v1/agent/run').map(request => JSON.parse(request.options.body).flow), ['token', 'mtls']);
});
test('trace and portal evidence is escaped, absent values stay absent, unsafe links are refused', () => {
  const doc = new JSDOM(traceEvidence({ traceId: '<img src=x>', spanId: '<script>', azureMonitorUrl: 'https://portal.azure.com/#q=x&other=%22value' }, 'Flow A')).window.document;
  assert.equal(doc.querySelector('img,script'), null);
  assert.match(doc.querySelector('code').textContent, /<img/);
  assert.equal(doc.querySelector('a').target, '_blank');
  for (const azureMonitorUrl of ['javascript:alert(1)', '//portal.azure.com', 'https://attacker.invalid', 'https://user:pass@portal.azure.com', 'https://portal.azure.com\\@evil.invalid', 'https://portal.azure.com/\n']) {
    const unsafe = new JSDOM(traceEvidence({ traceId: 'a'.repeat(32), azureMonitorUrl }, 'Flow B')).window.document;
    assert.equal(unsafe.querySelector('a'), null);
  }
  const absent = new JSDOM(traceEvidence({ azureMonitorUrl: 'https://portal.azure.com/#blade/example' }, 'Flow A')).window.document;
  assert.equal(absent.querySelector('a,code'), null);
  assert.equal(safeHttps('not a URL'), null);
  assert.equal(safeHttps(null), null);
  assert.match(renderResult({}, 'both'), /No evidence returned/);
  assert.match(renderResult({}, 'both'), /No answer returned/);
});
test('hosting blockers disable paid and credential controls without claiming a deployed process', async () => {
  for (const change of [{ hostingStatus: 'blocked' }, { hostingStatus: 'not-deployed' }, { hostingMode: 'local' }, { enabled: false }]) {
    const { doc } = setup('/', state(change));
    await start(doc);
    for (const button of doc.querySelectorAll('[data-run],#agent-enroll,#agent-register,#agent-verify,#agent-renew,#agent-retire'))
      assert.equal(button.disabled, true, button.id || button.dataset.run);
    assert.match(doc.querySelector('.hosting-state').textContent, /not ready/);
    assert.match(doc.querySelector('#agent-result').textContent, /Nothing is replayed or invented/);
  }
});
test('expired credentials never default, remain explicit denial choices, and cannot rotate', async () => {
  const expired = credential('expired', 'verified', 'issued', '2020-01-01');
  const { doc } = setup('/', state({ credentials: [expired] }));
  await start(doc);
  assert.equal(doc.querySelector('#agent-certificate').value, '');
  assert.equal(doc.querySelector('[data-run]').disabled, true);
  assert.match(doc.querySelector('.credential-warning').textContent, /No verified, active/);
  await select(doc, 'expired');
  assert.equal(doc.querySelector('[data-run]').disabled, false);
  assert.equal(doc.querySelector('#agent-renew').disabled, true);
  assert.equal(doc.querySelector('#agent-verify').disabled, true);
  assert.equal(doc.querySelectorAll('#agent-certificate option').length, 1);
  const missing = setup('/', state({ credentials: [] }));
  await start(missing.doc);
  assert.match(missing.doc.querySelector('.milestones').textContent, /No public certificate/);
});
test('lifecycle endpoints belong only to agent app and preserve operator confirmation', async () => {
  const pending = credential('pending', 'pending-registration');
  const { doc, requests, dom } = setup('/', state({ credentials: [credential(), credential('replacement'), pending] }));
  await start(doc);
  assert.equal(doc.querySelector('#agent-certificate').value, 'replacement');
  await click(doc, '#agent-renew');
  await select(doc, 'pending');
  assert.equal(doc.querySelector('#agent-register').disabled, false);
  await click(doc, '#agent-register');
  await click(doc, '#agent-verify');
  dom.window.confirm = () => false;
  const before = requests.length;
  await click(doc, '#agent-retire');
  assert.equal(requests.length, before);
  dom.window.confirm = () => true;
  await click(doc, '#agent-retire');
  await click(doc, '#agent-refresh');
  for (const suffix of ['/replacement/renew', '/pending/register', '/pending/verify', '/pending/retire'])
    assert.ok(requests.some(request => request.url === `/v1/agent${suffix}`));
  assert.ok(requests.every(request => !/^\/v1\/(?:certificates|foundry|demo)/.test(request.url)));
  const first = setup('/', state({ credentials: [] }));
  await start(first.doc);
  assert.equal(first.doc.querySelector('#agent-enroll').disabled, false);
  await click(first.doc, '#agent-enroll');
  assert.ok(first.requests.some(request => request.url === '/v1/agent/enroll'));
});
test('run failure clears stale evidence and controls recover after an error', async () => {
  const { doc, replies } = setup();
  await start(doc);
  await click(doc, '[data-run="both"]');
  replies['/v1/agent/run'] = new Error('Hosted invocation timed out');
  await click(doc, '[data-run="both"]');
  assert.match(doc.querySelector('#error').textContent, /timed out/);
  assert.match(doc.querySelector('#agent-result').textContent, /No result returned for this attempt/);
  assert.equal(doc.querySelector('#agent-result a'), null);
  assert.equal(doc.querySelector('[data-run="both"]').disabled, false);
  assert.equal(doc.querySelector('#agent-register').disabled, true);
});
test('secondary routes, fallback portal link and top-level failure report real state', async () => {
  for (const route of ['/status', '/about', '/reference', '/monitor']) {
    const { doc } = setup(route);
    await start(doc);
    assert.equal(doc.querySelector('#error').hidden, true);
    assert.equal(doc.querySelector('#content').getAttribute('aria-busy'), 'false');
  }
  const fallback = setup('/', state({ pkiUrl: 'javascript:alert(1)' }));
  await start(fallback.doc);
  assert.equal(fallback.doc.querySelector('.workspace-hero a').href, 'https://app-certboss-personal-xdpj7n.azurewebsites.net/');
  const failed = setup('/', state(), { '/v1/agent/status': new Error('Foundry unavailable') });
  await start(failed.doc);
  assert.match(failed.doc.querySelector('#content').textContent, /No hosted run is claimed/);
  assert.match(failed.doc.querySelector('#error').textContent, /Foundry unavailable/);
});
