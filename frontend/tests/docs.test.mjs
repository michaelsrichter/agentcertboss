import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile, readdir, mkdir, rm, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { JSDOM } from 'jsdom';
import { generateDocs, renderMarkdown, renderDiagram, safeUrl } from '../docs-build.mjs';
import { start } from '../src/app.mjs';
import { copyWebAssets } from '../build.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const docsRoot = path.resolve(root, '../docs');
const shell = await readFile(path.join(root, 'src/index.html'), 'utf8');
const agentShell = await readFile(path.join(root, 'agent/index.html'), 'utf8');

test('Markdown formats tables, headings, nested lists, code and document links', () => {
  const { html, headings } = renderMarkdown(`# A title

## Details

| Check | Result |
|---|---|
| **Identity** | Allowed |

1. First
   - Nested

\`\`\`csharp
if (a < b) { Print("<script>"); }
\`\`\`

[Trust](../security/auth.md#website-access)
[Contract](../api/openapi.yaml)
[Source](../../backend/Program.cs)

## Details
`, { file: 'architecture/diagram.md', files: new Set(['security/auth.md', 'api/openapi.yaml']) });
  const doc = new JSDOM(html).window.document;
  assert.equal(doc.querySelectorAll('table th[scope=col]').length, 2);
  assert.equal(doc.querySelector('td strong').textContent, 'Identity');
  assert.equal(doc.querySelector('ol ul li').textContent, 'Nested');
  assert.match(doc.querySelector('pre code').textContent, /a < b/);
  assert.equal(doc.querySelector('pre script'), null);
  assert.equal(doc.querySelector('a').getAttribute('href'), '/reference/docs/security/auth.html#website-access');
  assert.equal(doc.querySelectorAll('a')[1].getAttribute('href'), '/reference/docs/api/openapi.yaml');
  assert.match(doc.querySelector('.unpublished-link').textContent, /source-only/);
  assert.deepEqual(headings.map(h => h.id), ['a-title', 'details', 'details-1']);
});

test('untrusted Markdown cannot emit active HTML, scripts, attributes or unsafe URLs', () => {
  const { html } = renderMarkdown(`<script>alert(1)</script>

<img src=x onerror=alert(1)>

[bad](javascript:alert%281%29)
[bad](data:text/html,evil)
[bad](//evil.invalid)
[bad](https://good.invalid)
![tracker](https://evil.invalid/pixel.png)

\`\`\`html
</code><img src=x onerror=alert(1)>
\`\`\`
`, { file: 'README.md', files: new Set() });
  const doc = new JSDOM(html).window.document;
  assert.equal(doc.querySelector('script,iframe,object,img,[onerror]'), null);
  assert.equal(doc.querySelectorAll('a').length, 1);
  assert.equal(doc.querySelector('a').href, 'https://good.invalid/');
  assert.match(doc.querySelector('code').textContent, /<img src=x onerror/);
  for (const value of ['javascript:alert(1)', 'java%0ascript:alert(1)', '%2f%2fevil.invalid', '\\\\evil.invalid', 'data:text/html,a', 'vbscript:x']) {
    assert.equal(safeUrl(value), null, value);
  }
});

test('diagram SVG is local, escaped, labeled and includes complete text alternatives', () => {
  const source = JSON.stringify({
    title: 'Certificate ownership <unsafe>',
    summary: 'Private key stays local.',
    columns: [{ title: 'Runtime', steps: [
      { title: 'Create CSR', boundary: 'PRIVATE', kind: 'private', lines: ['<script>alert(1)</script>'], planned: true },
      { title: 'Register public key', boundary: 'TARGET', kind: 'identity', lines: ['Not verified'] }
    ] }]
  });
  const result = renderDiagram(source, 'safe-diagram');
  const svg = new JSDOM(result.svg, { contentType: 'image/svg+xml' }).window.document;
  assert.equal(svg.querySelector('script'), null);
  assert.equal(svg.querySelector('svg').getAttribute('role'), 'img');
  assert.match(svg.querySelector('desc').textContent, /numbered text/);
  assert.match(result.svg, /stroke-dasharray/);
  assert.match(result.alternative, /Create CSR/);
  assert.match(result.alternative, /Register public key/);
  const rendered = renderMarkdown(`\`\`\`certboss-diagram\n${source}\n\`\`\``, { file: 'diagram.md', files: new Set() });
  const image = new JSDOM(rendered.html).window.document.querySelector('img');
  assert.equal(image.getAttribute('width'), String(result.width));
  assert.equal(image.getAttribute('height'), String(result.height));
  assert.equal(image.hasAttribute('loading'), false);
  assert.throws(() => renderDiagram('{"columns":[]}', 'bad'), /Invalid diagram/);
});

test('all canonical docs publish into distinct branded shells with shared footer and source stamp', async () => {
  const target = path.join(root, '.artifacts', `docs-test-${process.pid}`);
  await mkdir(target, { recursive: true });
  try {
    const count = await generateDocs({
      docsRoot, target, shell,
      build: { revision: 'test-revision', sourceCommit: 'a'.repeat(40),
        message: 'Documentation test', builtAt: '2026-10-22T00:00:00.000Z' }
    });
    const manifest = JSON.parse(await readFile(path.join(target, 'reference/docs-manifest.json'), 'utf8'));
    assert.equal(count, manifest.length);
    assert.ok(count >= 36);
    const footerLinks = new JSDOM(shell).window.document.querySelectorAll('footer a');
    for (const item of [...manifest, { url: '/reference/docs/index.html' }]) {
      const html = await readFile(path.join(target, item.url), 'utf8');
      const doc = new JSDOM(html, { url: 'https://example.invalid' + item.url }).window.document;
      assert.ok(doc.querySelector('h1'), item.url);
      const links = [...doc.querySelectorAll('footer a')].filter(a => !a.closest('#build'));
      assert.equal(links.length, footerLinks.length);
      assert.deepEqual(links.map(a => a.getAttribute('href')),
        [...footerLinks].map(a => a.getAttribute('href')));
      assert.match(doc.querySelector('#build').textContent, /test-revision.*Documentation test/);
      assert.ok(doc.querySelector('script[src="/reference/docs-ui.mjs"]'));
      assert.equal(doc.querySelector('script:not([src])'), null);
      assert.equal(doc.querySelector('.language-mermaid, .language-certboss-diagram'), null);
      for (const element of doc.querySelectorAll('a[href],img[src]')) {
        const url = new URL(element.getAttribute('href') || element.getAttribute('src'), 'https://example.invalid');
        if (url.pathname.startsWith('/reference/docs/') || url.pathname.startsWith('/reference/assets/')) {
          assert.ok((await stat(path.join(target, decodeURIComponent(url.pathname)))).isFile(), url.pathname);
        }
      }
    }
    const images = await readdir(path.join(target, 'reference/assets'));
    assert.equal(images.filter(file => file.endsWith('.svg')).length, 1);
    const tour = new JSDOM(await readFile(path.join(target, 'reference/docs/code-tour.html'), 'utf8'));
    const sources = [...tour.window.document.querySelectorAll('a[href*="github.com/michaelsrichter/agentcertboss/blob/"]')];
    assert.ok(sources.length >= 10);
    assert.ok(sources.every(link =>
      new RegExp(`/blob/${'a'.repeat(40)}/.+#L\\d+-L\\d+$`).test(link.href)));
    const reference = new JSDOM(shell, { url: 'https://example.invalid/reference' });
    globalThis.fetch = async () => ({ ok: true, json: async () => ({ revision: 'test', message: 'test', builtAt: '2026-10-22' }) });
    await start(reference.window.document);
    for (const link of reference.window.document.querySelectorAll('#content a[href^="/reference/docs/"]')) {
      assert.ok((await stat(path.join(target, link.getAttribute('href')))).isFile(), link.href);
    }
    assert.equal(reference.window.document.querySelectorAll('#content a[href$=".txt"]').length, 0);
    assert.equal(reference.window.document.querySelector('header a[href="/foundry"],header a[href="/agent"]'), null);
    await generateDocs({
      docsRoot, target, shell: agentShell,
      build: { revision: 'same-build', sourceCommit: 'b'.repeat(40), message: 'Agent docs', builtAt: '2026-12-03T00:00:00Z' }
    });
    const agent = new JSDOM(await readFile(path.join(target, 'reference/docs/code-tour.html'), 'utf8')).window.document;
    assert.equal(agent.documentElement.dataset.app, 'certagent');
    assert.match(agent.title, /Certificate Agent Lab docs/);
    assert.match(agent.querySelector('header .brand').textContent, /Certificate Agent Lab/);
    assert.deepEqual([...agent.querySelectorAll('footer a')].filter(a => !a.closest('#build')).map(a => a.getAttribute('href')),
      [...new JSDOM(agentShell).window.document.querySelectorAll('footer a')].map(a => a.getAttribute('href')));
    assert.ok(agent.querySelector('header a[href="/monitor"]'));
    assert.match(agent.querySelector('#build').textContent, /same-build.*Agent docs/);
  } finally {
    await rm(target, { recursive: true, force: true });
  }
});

test('docs footer matches its app shell even when caller HTML contains the other product description', async () => {
  const directory = path.join(root, '.artifacts', `footer-test-${process.pid}`);
  const source = path.join(directory, 'docs');
  const withoutStamp = footer => {
    const copy = footer.cloneNode(true);
    copy.querySelector('#build').remove();
    return copy.outerHTML;
  };
  await mkdir(path.join(source, 'architecture'), { recursive: true });
  await writeFile(path.join(source, 'architecture', 'diagram.md'), '# System map\n\nDesign, not run evidence.\n');
  try {
    for (const [app, ownShell, otherShell] of [['agent', agentShell, shell], ['pki', shell, agentShell]]) {
      const expected = new JSDOM(ownShell).window.document;
      const description = expected.querySelector('footer > div:first-child p').innerHTML;
      const otherDescription = new JSDOM(otherShell).window.document.querySelector('footer > div:first-child p').innerHTML;
      const target = path.join(directory, app);
      await generateDocs({
        docsRoot: source, target,
        shell: ownShell.replace(description, otherDescription),
        build: { revision: 'footer-check', message: 'Footer parity', builtAt: '2026-12-03T23:00:00Z' }
      });
      for (const file of ['architecture/diagram.html', 'index.html']) {
        const doc = new JSDOM(await readFile(path.join(target, 'reference', 'docs', file), 'utf8')).window.document;
        assert.equal(withoutStamp(doc.querySelector('footer')), withoutStamp(expected.querySelector('footer')), `${app}: ${file}`);
        assert.equal(doc.querySelector('footer > div:first-child p').innerHTML, description);
        assert.match(doc.querySelector('#build').textContent, /footer-check.*Footer parity/);
      }
    }
  } finally { await rm(directory, { recursive: true, force: true }); }
});

test('build outputs never mix generic and agent-only modules', async () => {
  const target = path.join(root, '.artifacts', `asset-test-${process.pid}`);
  try {
    await copyWebAssets('pki', target);
    assert.deepEqual(await readdir(path.join(target, 'assets')), ['app.mjs']);
    assert.match(await readFile(path.join(target, 'index.html'), 'utf8'), /Agent Cert Boss/);
    assert.doesNotMatch(await readFile(path.join(target, 'assets/app.mjs'), 'utf8'), /\/v1\/agent\/|\/v1\/foundry\/|showMonitor/);
    await copyWebAssets('agent', target);
    assert.deepEqual(await readdir(path.join(target, 'assets')), ['app.mjs', 'monitor.mjs']);
    assert.match(await readFile(path.join(target, 'index.html'), 'utf8'), /Certificate Agent Lab/);
    assert.match(await readFile(path.join(target, 'styles.css'), 'utf8'), /base\.css/);
    assert.ok((await stat(path.join(target, 'base.css'))).isFile());
    assert.ok((await stat(path.join(target, 'shared/common.mjs'))).isFile());
    assert.doesNotMatch(await readFile(path.join(target, 'assets/app.mjs'), 'utf8'), /\/v1\/certificates\/enroll|\/v1\/demo\/|\/v1\/foundry\//);
  } finally { await rm(target, { recursive: true, force: true }); }
});

test('phone layouts stack run evidence, constrain tables, and keep each dark theme consistent', async () => {
  const pki = await readFile(path.join(root, 'src/styles.css'), 'utf8');
  const agent = await readFile(path.join(root, 'agent/styles.css'), 'utf8');
  assert.match(pki, /@media\(max-width:760px\)/);
  assert.match(pki, /\.grid,\.use-cases\{grid-template-columns:1fr/);
  assert.match(pki, /\.table-wrap\{overflow-x:auto;max-width:100%/);
  assert.match(agent, /\.run-grid,\.flow-evidence-grid,\.journey\{grid-template-columns:1fr/);
  for (const css of [pki, agent]) {
    const automatic = css.match(/@media\(prefers-color-scheme:dark\)\{:root:not\(\[data-theme=light\]\)\{([^}]+)\}\}/)?.[1];
    const explicit = css.match(/:root\[data-theme=dark\]\{([^}]+)\}/)?.[1];
    assert.ok(automatic);
    assert.equal(automatic, explicit);
    assert.equal(css.match(/prefers-color-scheme/g)?.length, 1);
  }
});
