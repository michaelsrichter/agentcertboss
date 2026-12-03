import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { JSDOM } from 'jsdom';
import { start, api, escapeHtml, isActive, summarize, formatDate, csrBase64 } from '../src/app.mjs';
import { initializeShell, renderBuild } from '../shared/common.mjs';

const html = await readFile(new URL('../src/index.html', import.meta.url), 'utf8');
const record = (id = 'cert_stock_01', status = 'issued') => ({
  certificateId: id, status, owner: { name: 'Stock service <unsafe>', useCase: 'service', reference: 'stock-01' },
  notBefore: '2026-01-01', notAfter: '2099-11-20T12:00:00Z', certificatePem: 'PUBLIC CERTIFICATE', chainPem: 'PUBLIC ISSUER'
});
function setup(route = '/', overrides = {}) {
  const dom = new JSDOM(html, { url: `http://localhost${route}` });
  dom.window.confirm = () => true;
  const requests = [];
  const replies = {
    '/v1/certificates': [record()], '/v1/issuer': { certificatePem: 'PUBLIC ISSUER', policies: [{ template: 'ClientAuthentication' }] },
    '/v1/events': [{ eventType: 'enrolled', detail: '<unsafe>', certificateId: record().certificateId, ownerReference: 'stock-01', timestamp: '2026-12-03' }],
    '/build.json': { revision: 'local', sourceCommit: 'a'.repeat(40), message: 'dev', builtAt: '2026-12-03' },
    '/health': { status: 'ok' }, '/v1/certificates/enroll/csr': record(),
    [`/v1/certificates/${record().certificateId}/revoke`]: record(undefined, 'revoked'), ...overrides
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
test('public fields are escaped and validity includes both dates', () => {
  assert.equal(escapeHtml('<&>"\''), '&lt;&amp;&gt;&quot;&#39;');
  assert.equal(escapeHtml(null), '');
  assert.deepEqual(summarize([record(), record('old', 'retired')]), { total: 2, active: 1, inactive: 1 });
  for (const change of [{ notAfter: '2020-01-01' }, { notAfter: 'invalid' }, { notBefore: '2200-01-01' }])
    assert.equal(isActive({ ...record(), ...change }), false);
  assert.equal(formatDate('invalid'), 'Unavailable');
});
test('CSR paste accepts a public request and explicitly refuses private keys', () => {
  const base64 = btoa('public signing request');
  assert.equal(csrBase64(`-----BEGIN CERTIFICATE REQUEST-----\n${base64}\n-----END CERTIFICATE REQUEST-----`), base64);
  assert.equal(csrBase64(base64), base64);
  for (const input of ['', 'not a request!', 'AAAAA'])
    assert.throws(() => csrBase64(input), /complete PEM/);
  assert.throws(() => csrBase64('-----BEGIN PRIVATE KEY-----\nAAAA\n-----END PRIVATE KEY-----'), /not a private key/);
});
test('generic inventory never calls agent routes and links only an external consumer', async () => {
  const { doc, requests } = setup();
  await start(doc);
  assert.equal(doc.querySelector('h1').textContent, 'Agent Cert Boss');
  assert.match(doc.querySelector('.boundary-notice').textContent, /No live EJBCA product/);
  assert.match(doc.querySelector('#content').textContent, /Service[\s\S]*Device[\s\S]*Automation/);
  assert.equal(doc.querySelector('unsafe'), null);
  assert.equal(doc.querySelector('a[href="/foundry"],a[href="/agent"],a[href="/monitor"]'), null);
  assert.equal(doc.querySelector('.workspace-hero a').href, 'https://app-certagent-personal-xdpj7n.azurewebsites.net/');
  assert.ok(requests.every(request => !/^\/v1\/(?:demo|foundry|agent|maintenance)/.test(request.url)));
  assert.equal(doc.querySelector('#content').getAttribute('aria-busy'), 'false');
  assert.match(doc.querySelector('#build').textContent, /Last updated/);
});
test('enrollment sends only public CSR and generic owner policy, then refreshes', async () => {
  const { doc, requests } = setup();
  await start(doc);
  doc.querySelector('#owner-name').value = 'Demo sensor';
  doc.querySelector('#owner-reference').value = 'sensor-01';
  doc.querySelector('#use-case').value = 'device';
  doc.querySelector('#subject').value = 'CN=sensor-01';
  doc.querySelector('#san').value = 'URI:urn:demo:sensor-01, DNS:sensor.invalid';
  doc.querySelector('#csr').value = btoa('public signing request');
  await doc.querySelector('form').onsubmit({ preventDefault() {} });
  const body = JSON.parse(requests.find(request => request.url === '/v1/certificates/enroll/csr').options.body);
  assert.deepEqual(body.owner, { name: 'Demo sensor', useCase: 'device', reference: 'sensor-01' });
  assert.deepEqual(body.san, ['URI:urn:demo:sensor-01', 'DNS:sensor.invalid']);
  assert.equal(body.policy.exportablePrivateKey, false);
  assert.deepEqual(body.metadata, { environment: 'azure-demo' });
  assert.equal(Object.keys(body).some(key => /agent|private/i.test(key)), false);
  await click(doc, '#refresh');
  doc.querySelector('#csr').value = '-----BEGIN PRIVATE KEY-----';
  const before = requests.length;
  await doc.querySelector('form').onsubmit({ preventDefault() {} });
  assert.equal(requests.length, before);
  assert.match(doc.querySelector('#error').textContent, /not a private key/);
  assert.equal(doc.querySelector('#enroll').disabled, false);
});
test('public download never contains a key; revocation handles confirmation and errors', async () => {
  const { doc, requests, dom, replies } = setup();
  await start(doc);
  const previousCreate = URL.createObjectURL;
  const previousRevoke = URL.revokeObjectURL;
  let downloaded;
  let revoked = false;
  URL.createObjectURL = blob => { downloaded = blob; return 'blob:public'; };
  URL.revokeObjectURL = () => { revoked = true; };
  dom.window.HTMLAnchorElement.prototype.click = () => {};
  try {
    await click(doc, '[data-download]');
    assert.equal(await downloaded.text(), 'PUBLIC CERTIFICATE\nPUBLIC ISSUER');
    assert.equal(revoked, true);
  } finally { URL.createObjectURL = previousCreate; URL.revokeObjectURL = previousRevoke; }
  dom.window.confirm = () => false;
  const before = requests.length;
  await click(doc, '[data-revoke]');
  assert.equal(requests.length, before);
  dom.window.confirm = () => true;
  await click(doc, '[data-revoke]');
  assert.deepEqual(JSON.parse(requests.find(request => request.url.endsWith('/revoke')).options.body), { reason: 'cessation_of_operation' });
  replies[`/v1/certificates/${record().certificateId}/revoke`] = new Error('Try later');
  await click(doc, '[data-revoke]');
  assert.match(doc.querySelector('#error').textContent, /Try later/);
});
test('empty, inactive, health, help and failure views remain generic and honest', async () => {
  const empty = setup('/', { '/v1/certificates': [], '/v1/events': [] });
  await start(empty.doc);
  assert.match(empty.doc.querySelector('#content').textContent, /No certificates yet/);
  assert.match(empty.doc.querySelector('#events').textContent, /No activity/);
  const retired = setup('/', { '/v1/certificates': [record('old', 'retired'), { ...record(), notAfter: '2020-01-01' }] });
  await start(retired.doc);
  assert.match(retired.doc.querySelector('#content').textContent, /Out of date/);
  assert.equal(retired.doc.querySelectorAll('[data-revoke]').length, 1);
  for (const route of ['/status', '/about', '/reference']) {
    const { doc } = setup(route);
    await start(doc);
    assert.equal(doc.querySelector('#error').hidden, true);
    assert.equal(doc.querySelector('#content').getAttribute('aria-busy'), 'false');
  }
  for (const [route, overrides] of [['/foundry', {}], ['/', { '/v1/certificates': new Error('Service unavailable'), '/build.json': new Error('offline') }]]) {
    const { doc } = setup(route, overrides);
    await start(doc);
    assert.match(doc.querySelector('#content').textContent, /Could not load/);
    assert.equal(doc.querySelector('#error').hidden, false);
  }
});
test('themes use separate storage keys, support auto, and work without storage', async () => {
  const { doc, dom } = setup('/about');
  await start(doc);
  await click(doc, '#theme');
  assert.equal(doc.documentElement.dataset.theme, 'dark');
  assert.equal(dom.window.localStorage.getItem('certboss-theme'), 'dark');
  await click(doc, '[data-theme-choice="light"]');
  assert.equal(doc.documentElement.dataset.theme, 'light');
  await click(doc, '[data-theme-choice="auto"]');
  assert.equal(dom.window.localStorage.getItem('certboss-theme'), null);
  assert.equal(doc.documentElement.hasAttribute('data-theme'), false);
  const opaque = new JSDOM(html);
  initializeShell(opaque.window.document);
  opaque.window.document.querySelector('#theme').onclick();
  assert.equal(opaque.window.document.documentElement.dataset.theme, 'dark');
  assert.match(renderBuild({ revision: 'local', builtAt: 'invalid', message: '<unsafe>' }), /&lt;unsafe&gt;/);
  const early = new JSDOM(html, { url: 'https://pki.invalid', runScripts: 'outside-only' });
  early.window.localStorage.setItem('certboss-theme', 'dark');
  early.window.eval(await readFile(new URL('../shared/theme.js', import.meta.url), 'utf8'));
  assert.equal(early.window.document.documentElement.dataset.theme, 'dark');
  assert.ok(html.indexOf('/shared/theme.js') < html.indexOf('/styles.css'));
});
test('API exposes useful errors including throttling and failed JSON errors', async () => {
  globalThis.fetch = async () => ({ ok: false, status: 400, json: async () => ({ message: 'Invalid CSR' }) });
  await assert.rejects(() => api('/test', {}), /Invalid CSR/);
  globalThis.fetch = async () => ({ ok: false, status: 429, json: async () => { throw Error(); } });
  await assert.rejects(() => api('/test'), /Wait one minute/);
  globalThis.fetch = async () => ({ ok: false, status: 401, json: async () => ({}) });
  await assert.rejects(() => api('/test'), /Check sign-in/);
});
