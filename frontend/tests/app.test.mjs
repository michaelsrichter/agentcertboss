import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { JSDOM } from 'jsdom';
import { start, api, escapeHtml, summarize, formatDate } from '../src/app.mjs';

const html = await readFile(new URL('../src/index.html', import.meta.url), 'utf8');
const record = (id = 'cert_123456789012', status = 'issued') => ({
  certificateId: id, status, agent: { agentName: 'demo-agent' }, notAfter: '2099-11-20T12:00:00Z'
});
const live = { enabled: true, credentialIds: ['cert_123456789012'], patternAConfigured: false };
function setup(route, overrides = {}) {
  const dom = new JSDOM(html, { url: `http://localhost${route}` });
  dom.window.confirm = () => true;
  const requests = [];
  const replies = {
    '/v1/certificates': [record()],
    '/v1/demo/status': live,
    '/v1/events': [{ eventType: 'enrolled', detail: '<unsafe>', certificateId: record().certificateId, timestamp: '2026-10-21' }],
    '/build.json': { revision: 'local', message: 'dev', builtAt: '2026-10-21' },
    '/health': { status: 'ok' },
    '/v1/foundry/status': { enabled: false, credentials: [] },
    '/v1/demo/enroll': record(),
    '/v1/demo/reset': { reset: true },
    [`/v1/demo/${record().certificateId}/renew`]: record(),
    [`/v1/certificates/${record().certificateId}/revoke`]: record(undefined, 'retired'),
    [`/v1/certificates/${record().certificateId}/download`]: { contentBase64: btoa('PUBLIC CERT') },
    '/v1/demo/call': { statusCode: 200, transport: 'real-mtls', thumbprintSha256: 'ABC', responseBody: '<secret is not HTML>' },
    ...overrides
  };
  globalThis.fetch = async (url, options) => {
    requests.push({ url, options });
    if (replies[url] instanceof Error) throw replies[url];
    if (!(url in replies)) throw new Error(`Unexpected request: ${url}`);
    return { ok: true, json: async () => replies[url] };
  };
  return { doc: dom.window.document, requests, replies, dom };
}
const click = async (doc, id) => {
  const button = doc.querySelector(id);
  await button.onclick({ currentTarget: button });
};
test('escapes untrusted fields and counts certificate states', () => {
  assert.equal(escapeHtml('<&>"\''), '&lt;&amp;&gt;&quot;&#39;');
  assert.equal(escapeHtml(null), '');
  assert.deepEqual(summarize([record(), record('old', 'retired')]), { total: 2, active: 1, inactive: 1 });
  assert.deepEqual(summarize([{ ...record(), notAfter: '2020-01-01' }, { ...record(), notAfter: 'invalid' }]), { total: 2, active: 0, inactive: 2 });
  assert.equal(formatDate('invalid'), 'Unavailable');
});
test('request logs route opens the monitor view without calling the agent', async () => {
  const { doc, requests } = setup('/monitor', {
    '/v1/monitor/status': { enabled: false, savedFields: ['traceId'], excluded: ['private keys'], recentLocalEvents: [] }
  });
  await start(doc);
  assert.equal(doc.querySelector('a[data-route="/monitor"]').getAttribute('aria-current'), 'page');
  assert.match(doc.querySelector('h1').textContent, /See the request. Not the key/);
  assert.match(doc.querySelector('#monitor-state').textContent, /No cloud delivery is claimed/);
  assert.deepEqual(requests.map(request => request.url), ['/v1/monitor/status', '/build.json']);
});
test('API exposes failure messages and never hides rate limits', async () => {
  globalThis.fetch = async () => ({ ok: false, status: 400, json: async () => ({ message: 'Invalid asset' }) });
  await assert.rejects(() => api('/test', {}), /Invalid asset/);
  globalThis.fetch = async () => ({ ok: false, status: 429, json: async () => { throw Error(); } });
  await assert.rejects(() => api('/test'), /Wait one minute/);
  globalThis.fetch = async () => ({ ok: false, status: 401, json: async () => ({}) });
  await assert.rejects(() => api('/test'), /Check sign-in/);
});
test('inventory loads, escapes activity, changes theme, enrolls, retires, downloads', async () => {
  const { doc, requests, dom } = setup('/');
  await start(doc);
  assert.match(doc.querySelector('#content').textContent, /demo-agent/);
  assert.equal(doc.querySelector('#events').querySelector('unsafe'), null);
  await click(doc, '#theme');
  assert.equal(doc.documentElement.dataset.theme, 'dark');
  await click(doc, '#theme');
  assert.equal(dom.window.localStorage.getItem('theme'), 'light');
  await click(doc, '#enroll');
  await click(doc, '#refresh');
  await click(doc, '[data-retire]');
  assert.ok(requests.some(r => r.url.endsWith('/revoke')));
  const previousCreate = URL.createObjectURL;
  const previousRevoke = URL.revokeObjectURL;
  let revoked = false;
  URL.createObjectURL = () => 'blob:test';
  URL.revokeObjectURL = () => { revoked = true; };
  dom.window.HTMLAnchorElement.prototype.click = () => {};
  try { await click(doc, '[data-download]'); assert.equal(revoked, true); }
  finally { URL.createObjectURL = previousCreate; URL.revokeObjectURL = previousRevoke; }
  dom.window.confirm = () => false;
  const count = requests.length;
  await click(doc, '[data-retire]');
  assert.equal(requests.length, count);
});
test('empty inventory and inactive certificate have honest states', async () => {
  const { doc } = setup('/', { '/v1/certificates': [], '/v1/events': [] });
  await start(doc);
  assert.match(doc.querySelector('#content').textContent, /No certificates yet/);
  assert.match(doc.querySelector('#events').textContent, /No activity/);
  const other = setup('/', { '/v1/certificates': [record('old', 'retired')], '/v1/demo/status': { ...live, enabled: false } });
  await start(other.doc);
  assert.equal(other.doc.querySelector('[data-retire]'), null);
  assert.equal(other.doc.querySelector('#enroll').disabled, true);
});
test('agent calls real transport, shows allow and denial, rotates, retires and resets', async () => {
  const { doc, replies, requests } = setup('/agent');
  await start(doc);
  assert.match(doc.querySelector('#content').textContent, /not an artificial intelligence \(AI\) model/);
  await click(doc, '#call');
  assert.match(doc.querySelector('#result').textContent, /Access allowed/);
  assert.equal(doc.querySelector('#result secret'), null);
  replies['/v1/demo/call'].statusCode = 403;
  await click(doc, '#call');
  assert.match(doc.querySelector('#result').textContent, /Access denied/);
  const select = doc.querySelector('#certificate');
  select.onchange({ target: select });
  await click(doc, '#rotate');
  await click(doc, '#retire');
  await click(doc, '#issue');
  await click(doc, '#reset');
  assert.ok(requests.some(r => r.url === '/v1/demo/reset'));
});
test('agent empty, disabled, cancelled reset and operation failure states', async () => {
  const { doc, dom, replies, requests } = setup('/agent');
  await start(doc);
  dom.window.confirm = () => false;
  const count = requests.length;
  await click(doc, '#reset');
  assert.equal(requests.length, count);
  replies['/v1/demo/call'] = new Error('Secure connection failed');
  await click(doc, '#call');
  assert.match(doc.querySelector('#error').textContent, /Secure connection failed/);
  assert.equal(doc.querySelector('#call').disabled, false);
  const empty = setup('/agent', { '/v1/certificates': [], '/v1/demo/status': { ...live, enabled: false } });
  await start(empty.doc);
  assert.equal(empty.doc.querySelector('#call').disabled, true);
  assert.match(empty.doc.querySelector('#error').textContent, /disabled/);
});
test('health, narrative and reference pages render and build errors remain explicit', async () => {
  for (const route of ['/status', '/about', '/reference', '/foundry']) {
    const { doc } = setup(route);
    await start(doc);
    assert.equal(doc.querySelector('#content').getAttribute('aria-busy'), 'false');
    assert.equal(doc.querySelector('#error').hidden, true);
  }
  const { doc } = setup('/status', { '/v1/demo/status': { ...live, enabled: false, patternAConfigured: true }, '/build.json': new Error('offline') });
  await start(doc);
  assert.match(doc.querySelector('#content').textContent, /Configured - inspect live evidence below/);
  assert.match(doc.querySelector('#build').textContent, /not a verified release/);
});
test('unavailable API shows recovery rather than fake data', async () => {
  const { doc } = setup('/', { '/v1/certificates': new Error('Service unavailable') });
  await start(doc);
  assert.match(doc.querySelector('#error').textContent, /Service unavailable/);
  assert.match(doc.querySelector('#content').textContent, /Could not load/);
});
test('PKI console labels the mock, preserves real inventory and links the separate agent workspace and source', async () => {
  const { doc } = setup('/');
  await start(doc);
  assert.equal(doc.documentElement.dataset.workspace, 'pki');
  assert.equal(doc.querySelector('h1').textContent, 'Agent Cert Boss');
  assert.match(doc.querySelector('.boundary-notice').textContent, /No live EJBCA deployment/);
  assert.match(doc.querySelector('#content').textContent, /credential for the scripted lab, not a real child Entra Agent ID/);
  assert.equal(doc.querySelector('.workspace-hero a').getAttribute('href'), '/foundry');
  assert.equal(doc.querySelectorAll('.pki-journey li').length, 5);
  assert.ok(doc.querySelector('[data-download]'));
  assert.ok(doc.querySelector('[data-retire]'));
  assert.ok(doc.querySelector('.reference-strip a[href="/reference/docs/code-tour.html"]'));
  assert.ok(doc.querySelector('.reference-strip a[href="/reference/docs/api/authentication-stack.html"]'));
  assert.ok(doc.querySelector('footer a[href="https://github.com/michaelsrichter/agentcertboss"]'));
  const reference = setup('/reference');
  await start(reference.doc);
  assert.ok(reference.doc.querySelector('#content a[href="https://github.com/michaelsrichter/agentcertboss"]'));
  assert.doesNotMatch(reference.doc.querySelector('#content').textContent, /No public source repository/);
});
test('expired scripted certificates remain available for denial but are not defaults or rotation candidates', async () => {
  const expired = { ...record(), notAfter: '2020-01-01' };
  const { doc } = setup('/agent', { '/v1/certificates': [expired] });
  await start(doc);
  assert.equal(doc.querySelector('#certificate').value, '');
  assert.equal(doc.querySelector('#call').disabled, true);
  await doc.querySelector('#certificate').onchange({ target: { value: expired.certificateId } });
  assert.equal(doc.querySelector('#call').disabled, false);
  assert.equal(doc.querySelector('#rotate').disabled, true);
  assert.equal(doc.querySelectorAll('#certificate option').length, 2);
});
