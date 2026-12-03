import { test } from 'node:test';
import assert from 'node:assert/strict';
import { JSDOM } from 'jsdom';
import { showMonitor } from '../agent/monitor.mjs';
import { escapeHtml, formatDate } from '../src/app.mjs';

async function setup(enabled = true, logs = { queriedAt: '2026-12-03', rows: [] }) {
  const dom = new JSDOM('<main id="content"></main>');
  const requests = [];
  await showMonitor(dom.window.document, {
    escapeHtml, formatDate,
    api: async path => {
      requests.push(path);
      if (path.endsWith('/status')) return {
        enabled, savedFields: ['time', '<safe>'], excluded: ['private keys', 'passwords'], recentLocalEvents: []
      };
      if (logs instanceof Error) throw logs;
      return logs;
    }
  });
  return { doc: dom.window.document, requests };
}
test('local rows never claim Azure delivery and disabled logging cannot query', async () => {
  const { doc, requests } = await setup(false);
  assert.equal(doc.querySelector('#monitor-refresh').disabled, true);
  assert.match(doc.querySelector('#monitor-state').textContent, /No cloud delivery is claimed/);
  assert.match(doc.querySelector('#content').textContent, /not proof of cloud delivery/);
  assert.equal(doc.querySelector('safe'), null);
  assert.equal(requests.length, 1);
});
test('cloud refresh shows real returned rows and escapes untrusted fields', async () => {
  const { doc } = await setup(true, {
    queriedAt: '2026-12-03', rows: [{
      time: '2026-12-03', step: 'access_check', flow: 'direct_mtls',
      statusCode: 0, durationMs: 17, outcome: 'no_http_response', traceId: '<img src=x>'
    }]
  });
  await doc.querySelector('#monitor-refresh').onclick();
  assert.match(doc.querySelector('#monitor-state').textContent, /1 stored rows/);
  assert.match(doc.querySelector('#monitor-rows').textContent, /no http response/);
  assert.doesNotMatch(doc.querySelector('#monitor-rows').textContent, /HTTP 0/);
  assert.equal(doc.querySelector('img'), null);
});
test('empty cloud results and query failure are not shown as successful delivery', async () => {
  const empty = await setup();
  await empty.doc.querySelector('#monitor-refresh').onclick();
  assert.match(empty.doc.querySelector('#monitor-rows').textContent, /No matching cloud rows yet/);
  const failed = await setup(true, new Error('Reader role missing'));
  await failed.doc.querySelector('#monitor-refresh').onclick();
  assert.match(failed.doc.querySelector('#monitor-state').textContent, /Could not read cloud logs.*Reader role missing/);
  assert.equal(failed.doc.querySelector('#monitor-refresh').disabled, false);
});
