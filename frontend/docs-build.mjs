import { readdir, readFile, mkdir, writeFile, copyFile, rm } from 'node:fs/promises';
import path from 'node:path';
import { Marked } from 'marked';
import sanitizeHtml from 'sanitize-html';
import { renderBuild } from './shared/common.mjs';

export const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, c =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c]);
const slug = text => text.toLowerCase().replace(/<[^>]*>/g, '').replace(/[^\p{L}\p{N} _-]/gu, '').trim().replace(/\s+/g, '-') || 'section';
const publicPath = file => `/reference/docs/${file.split('/').map(encodeURIComponent).join('/').replace(/\.md$/i, '.html')}`;

export function safeUrl(value, file = 'README.md', files = new Set()) {
  let url = String(value).trim();
  // Reject obfuscated schemes, protocol-relative URLs, and Windows paths.
  let decoded;
  try { decoded = decodeURIComponent(url); } catch { return null; }
  if (/[\u0000-\u0020\u007f\\]/u.test(decoded) || decoded.startsWith('//')) return null;
  if (/^[a-z][a-z\d+.-]*:/i.test(decoded)) {
    return /^https?:\/\//i.test(decoded) ? url : null;
  }
  if (url.startsWith('#') || url.startsWith('/')) return url;
  const [pathname, suffix = ''] = url.split(/(?=[?#])/s, 2);
  const resolved = path.posix.normalize(path.posix.join(path.posix.dirname(file), decodeURIComponent(pathname)));
  if (resolved.startsWith('../') || !files.has(resolved)) return null;
  return publicPath(resolved) + suffix;
}

export function renderDiagram(source, id) {
  const data = JSON.parse(source);
  if (!data.title || !Array.isArray(data.columns) || data.columns.length < 1 || data.columns.length > 3)
    throw new Error(`Invalid diagram ${id}`);
  const palette = {
    host: ['#e3efff', '#244d91'], identity: ['#eee6ff', '#654395'],
    private: ['#dff6ee', '#17624b'], warning: ['#fff0d7', '#845000']
  };
  const width = data.columns.length * 390 + 30;
  const height = Math.max(...data.columns.map(c => c.steps.length)) * 160 + 100;
  const e = escapeHtml;
  let svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${width} ${height}" role="img" aria-labelledby="${id}-title ${id}-desc"><title id="${id}-title">${e(data.title)}</title><desc id="${id}-desc">${e(data.summary)} Read the numbered text alternative below for every step.</desc><defs><marker id="${id}-arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse"><path d="M0 0L10 5L0 10Z" fill="#536477"/></marker></defs><rect width="${width}" height="${height}" rx="14" fill="#f4f7fc"/>`;
  const alternatives = [];
  data.columns.forEach((column, columnIndex) => {
    const x = 20 + columnIndex * 390;
    svg += `<text x="${x + 175}" y="32" text-anchor="middle" fill="#253851" font-family="system-ui,sans-serif" font-size="17" font-weight="700">${e(column.title)}</text>`;
    alternatives.push(`<h4>${e(column.title)}</h4><ol>`);
    column.steps.forEach((step, i) => {
      const y = 55 + i * 160;
      const [fill, stroke] = palette[step.kind] || palette.host;
      const lines = step.lines || [];
      if (lines.length > 3 || [step.title, step.boundary, ...lines].some(line => typeof line !== 'string' || line.length > 45))
        throw new Error(`Keep diagram ${id} labels below 46 characters and three detail lines.`);
      svg += `<rect x="${x}" y="${y}" width="350" height="118" rx="10" fill="${fill}" stroke="${stroke}" stroke-width="2"/>`;
      svg += `<text x="${x + 15}" y="${y + 22}" fill="${stroke}" font-family="system-ui,sans-serif" font-size="11" font-weight="700">${e(step.boundary)}</text>`;
      svg += `<text x="${x + 15}" y="${y + 47}" fill="#152d45" font-family="system-ui,sans-serif" font-size="15" font-weight="700">${i + 1}. ${e(step.title)}</text>`;
      lines.forEach((line, lineIndex) => {
        svg += `<text x="${x + 15}" y="${y + 68 + lineIndex * 18}" fill="#253851" font-family="system-ui,sans-serif" font-size="13">${e(line)}</text>`;
      });
      if (i < column.steps.length - 1) {
        svg += `<path d="M${x + 175} ${y + 120}v35" stroke="#536477" stroke-width="2" marker-end="url(#${id}-arrow)" ${step.planned ? 'stroke-dasharray="5 4"' : ''}/>`;
        if (step.next) svg += `<text x="${x + 185}" y="${y + 143}" fill="#394f67" font-family="system-ui,sans-serif" font-size="11">${e(step.next)}</text>`;
      }
      alternatives.push(`<li><strong>${e(step.title)}</strong> — ${e(step.boundary)}. ${lines.map(e).join('. ')}.${step.next ? ` Next: ${e(step.next)}.` : ''}${step.planned ? ' Dashed arrow: target integration, not verified.' : ''}</li>`);
    });
    alternatives.push('</ol>');
  });
  svg += '</svg>';
  return { svg, title: data.title, alternative: alternatives.join(''), summary: data.summary, width, height };
}

export function renderMarkdown(markdown, { file, files, diagrams = [] }) {
  const headings = [];
  const ids = new Map();
  const renderer = {
    html({ text }) { return escapeHtml(text); },
    heading({ tokens, depth }) {
      const text = this.parser.parseInline(tokens);
      const base = slug(text);
      const count = ids.get(base) || 0;
      ids.set(base, count + 1);
      const id = count ? `${base}-${count}` : base;
      headings.push({ depth, id, text: text.replace(/<[^>]+>/g, '') });
      return `<h${depth} id="${id}">${text}</h${depth}>`;
    },
    link({ href, tokens }) {
      const url = safeUrl(href, file, files);
      const text = this.parser.parseInline(tokens);
      return url ? `<a href="${escapeHtml(url)}">${text}</a>` : `<span class="unpublished-link">${text} <small>(source-only link)</small></span>`;
    },
    image({ href, text }) {
      const url = safeUrl(href, file, files);
      // Do not allow remote tracking images or active SVG supplied by Markdown.
      return url && url.startsWith('/reference/docs/') && /\.(png|jpe?g|webp|gif)$/i.test(url)
        ? `<img src="${escapeHtml(url)}" alt="${escapeHtml(text)}" loading="lazy">`
        : `<span>Image: ${escapeHtml(text)}</span>`;
    },
    code({ text, lang }) {
      if (lang === 'certboss-diagram') {
        const id = `diagram-${diagrams.length + 1}`;
        const diagram = renderDiagram(text, id);
        diagrams.push({ ...diagram, id, file });
        return `<figure><figcaption>${escapeHtml(diagram.title)}</figcaption><p>${escapeHtml(diagram.summary)}</p><p class="muted">Colors: blue = hosting; purple = identity; green = private certificate checks; gold = limits. Dashed arrows = target, not verified. Use the scroll area or open the full image.</p><div class="diagram-scroll" tabindex="0" role="region" aria-label="${escapeHtml(diagram.title)}: scroll to explore"><img class="architecture-diagram" width="${diagram.width}" height="${diagram.height}" src="/reference/assets/${encodeURIComponent(file.replace(/\.md$/i, '').replaceAll('/', '-'))}-${id}.svg" alt="${escapeHtml(diagram.title)}. Detailed numbered text follows."></div><p><a href="/reference/assets/${encodeURIComponent(file.replace(/\.md$/i, '').replaceAll('/', '-'))}-${id}.svg">Open full-size diagram</a></p><details><summary>Read diagram as text</summary>${diagram.alternative}</details></figure>`;
      }
      return `<pre tabindex="0"><code${lang ? ` class="language-${escapeHtml(lang.split(/\s/)[0])}"` : ''}>${escapeHtml(text)}</code></pre>`;
    },
    table(token) {
      const cells = (row, tag) => row.map(cell => `<${tag}${tag === 'th' ? ' scope="col"' : ''}>${this.parser.parseInline(cell.tokens)}</${tag}>`).join('');
      return `<div class="table-wrap" tabindex="0" role="region" aria-label="Scrollable documentation table"><table><thead><tr>${cells(token.header, 'th')}</tr></thead><tbody>${token.rows.map(row => `<tr>${cells(row, 'td')}</tr>`).join('')}</tbody></table></div>`;
    }
  };
  const parser = new Marked({ gfm: true, breaks: false, renderer });
  const html = sanitizeHtml(parser.parse(markdown), {
    allowedTags: [...sanitizeHtml.defaults.allowedTags, 'img', 'figure', 'figcaption', 'details', 'summary', 'input'],
    allowedAttributes: {
      ...sanitizeHtml.defaults.allowedAttributes,
      '*': ['id', 'class', 'tabindex', 'role', 'aria-label'],
      th: ['scope'], img: ['src', 'alt', 'loading', 'width', 'height'], a: ['href'],
      input: ['type', 'checked', 'disabled']
    },
    allowedSchemes: ['https', 'http'],
    allowProtocolRelative: false
  });
  return { html, headings };
}

async function inventory(directory, prefix = '') {
  const result = [];
  for (const entry of await readdir(directory, { withFileTypes: true })) {
    const relative = prefix + entry.name;
    if (entry.isDirectory()) result.push(...await inventory(path.join(directory, entry.name), relative + '/'));
    else if (entry.isFile()) result.push(relative);
  }
  return result.sort();
}

export async function generateDocs({ docsRoot, target, shell, build }) {
  const all = await inventory(docsRoot);
  const files = new Set(all);
  const documents = all.filter(file => /\.md$/i.test(file));
  const destination = path.join(target, 'reference', 'docs');
  // Only generated directories are replaced; compatibility .txt files stay intact.
  await rm(destination, { recursive: true, force: true });
  await rm(path.join(target, 'reference', 'assets'), { recursive: true, force: true });
  await mkdir(path.join(target, 'reference', 'assets'), { recursive: true });
  const items = await Promise.all(documents.map(async file => {
    let source = await readFile(path.join(docsRoot, file), 'utf8');
    const snippets = [...source.matchAll(/```source-snippet\r?\n([\s\S]*?)\r?\n```/g)];
    for (const match of snippets) {
      const spec = JSON.parse(match[1]);
      const allowed = new Set([
        'backend/CertificateAgent/Program.cs',
        'backend/CertificateAgent/AgentWorkload.cs',
        'backend/CertificateAgent/AgentCertificateClient.cs',
        'backend/CertificateAgent/PkiClient.cs',
        'backend/CertificateAgent/CredentialVault.cs',
        'backend/CertificateAgent/RequestTelemetry.cs',
        'backend/CertificateAgent/MonitorReader.cs',
        'backend/CertificateAgent/MaintenanceApi.cs',
        'backend/CertificateAgent/TraceLinks.cs',
        'backend/CertificateAgent/FrameworkReasoner.cs',
        'backend/CertificateAgent/CertificateTransport.cs',
        'backend/AgentCertBoss.Api/CertificateService.cs',
        'backend/AgentCertBoss.Api/CertificateAuthority.cs',
        'backend/AgentCertBoss.Api/Program.cs',
        'backend/AgentCertBoss.Api/SharedPasswordAccess.cs',
        'tools/foundry-operator.ps1'
      ]);
      if (!allowed.has(spec.file) || !Number.isInteger(spec.lines) || spec.lines < 1 || spec.lines > 24 ||
          typeof spec.anchor !== 'string' || !spec.anchor.trim())
        throw new Error(`Invalid source tour excerpt in ${file}`);
      const lines = (await readFile(path.join(docsRoot, '..', spec.file), 'utf8')).split(/\r?\n/);
      const anchors = lines.flatMap((line, index) => line.includes(spec.anchor) ? [index] : []);
      if (anchors.length !== 1) throw new Error(`Code-tour anchor must match once: ${spec.file}: ${spec.anchor}`);
      const start = anchors[0];
      if (start + spec.lines > lines.length) throw new Error(`Code-tour excerpt exceeds source: ${spec.file}`);
      const extension = path.extname(spec.file) === '.cs' ? 'csharp' : 'powershell';
      const excerpt = lines.slice(start, start + spec.lines).join('\n');
      const sourceRef = /^[a-f0-9]{40,64}$/.test(build.sourceCommit ?? '') && !build.revision.startsWith('Local changes')
        ? build.sourceCommit : 'main';
      const sourceUrl = `https://github.com/michaelsrichter/agentcertboss/blob/${sourceRef}/${spec.file}#L${start + 1}-L${start + spec.lines}`;
      source = source.replace(match[0], `Source: [\`${spec.file}\`, lines ${start + 1}-${start + spec.lines}](${sourceUrl}). Extracted from this build; the deployed excerpt is shown below.\n\n\`\`\`${extension}\n${excerpt}\n\`\`\``);
    }
    const title = source.match(/^#\s+(.+)$/m)?.[1] || file;
    return { file, title, source, group: file.includes('/') ? file.split('/')[0] : 'Start here' };
  }));
  const nav = `<nav aria-label="Documentation pages">${[...new Set(items.map(item => item.group))].map(group =>
    `<details open><summary>${escapeHtml(group === 'adr' ? 'Design decisions' : group)}</summary><ul>${items.filter(item => item.group === group).map(item =>
      `<li><a href="${publicPath(item.file)}">${escapeHtml(item.title)}</a></li>`).join('')}</ul></details>`).join('')}</nav>`;
  const app = shell.match(/data-app="([^"]+)"/)?.[1] || 'certboss';
  // The selected app shell owns every footer word, not just its brand name.
  // Read that source directly so a reused docs template cannot mix products.
  const appShell = await readFile(new URL(app === 'certagent' ? './agent/index.html' : './src/index.html', import.meta.url), 'utf8');
  const footer = appShell.match(/<footer>[\s\S]*?<\/footer>/)?.[0];
  if (!footer) throw new Error('Shared app footer was not found.');
  const stampedFooter = footer.replace(/<p id="build">[\s\S]*?<\/p>/, `<p id="build">${renderBuild(build)}</p>`);
  const header = shell.match(/<header>[\s\S]*?<\/header>/)?.[0];
  if (!header) throw new Error('Shared app header was not found.');
  const brand = app === 'certagent' ? 'Certificate Agent Lab' : 'Agent Cert Boss';
  const page = (title, body, toc = '') => `<!doctype html><html lang="en" data-app="${escapeHtml(app)}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light dark"><title>${escapeHtml(title)} | ${brand} docs</title><script src="/shared/theme.js"></script><link rel="icon" href="/icon.svg"><link rel="stylesheet" href="/styles.css"><link rel="stylesheet" href="/reference/docs.css"><script type="module" src="/reference/docs-ui.mjs"></script></head><body><a class="skip" href="#main">Skip to content</a>${header}<div class="notice"><strong>For demo purposes only</strong><span>Technical reference. Design, reported state, and observed runs are labeled separately.</span></div><div class="docs-layout"><aside class="docs-sidebar"><a href="/reference/docs/index.html">All documentation</a>${nav}</aside><main id="main" class="docs-main" tabindex="-1"><p class="eyebrow">Technical reference</p>${toc}${body}</main></div>${stampedFooter}</body></html>`;
  for (const item of items) {
    const diagrams = [];
    const rendered = renderMarkdown(item.source, { file: item.file, files, diagrams });
    const toc = rendered.headings.filter(h => h.depth === 2 || h.depth === 3);
    const contents = toc.length ? `<details class="page-contents"><summary>On this page</summary><ul>${toc.map(h => `<li><a href="#${h.id}">${escapeHtml(h.text)}</a></li>`).join('')}</ul></details>` : '';
    const output = path.join(destination, item.file.replace(/\.md$/i, '.html'));
    await mkdir(path.dirname(output), { recursive: true });
    await writeFile(output, page(item.title, rendered.html, contents));
    for (const diagram of diagrams) {
      await writeFile(path.join(target, 'reference', 'assets', `${item.file.replace(/\.md$/i, '').replaceAll('/', '-')}-${diagram.id}.svg`), diagram.svg);
    }
  }
  const index = `<h1>Explore the documentation</h1><p>Start with the system map, then follow a certificate from its key to an access check.</p><div class="docs-cards">${[
    ['architecture/diagram.md', 'Architecture maps', 'Explore deployment boundaries, certificate association, authentication, and rotation.'],
    ['architecture/foundry-benefits.md', 'Why Foundry and Agent ID?', 'Understand the benefits, separate responsibilities, and current limits.'],
    ['code-tour.md', 'Code tour', 'Follow the implementation and see what each certificate check proves.'],
    ['api/authentication-stack.md', 'APIs and SDKs', 'See each certificate, identity and authentication interface used by this demo.'],
    ['telemetry/events.md', 'Safe request logs', 'See what Azure Monitor stores, what stays out, and how to check delivery.'],
    ['cost/README.md', 'Costs and scale', 'Plan fixed hosting costs and usage-based charges without confusing estimates with bills.'],
    ['operations/known-issues.md', 'Status and gaps', 'See deployment limits and work that is not verified yet.'],
    ['README.md', 'Documentation home', 'Read the standards status and topic map.']
  ].filter(([file]) => files.has(file)).map(([file, title, description]) => `<section class="card"><h2><a href="${publicPath(file)}">${title}</a></h2><p>${description}</p></section>`).join('')}</div><h2>Every page</h2>${nav}`;
  await mkdir(destination, { recursive: true });
  await writeFile(path.join(destination, 'index.html'), page('Documentation index', index));
  // Non-Markdown documents are downloadable only from a safe passive-format allowlist.
  for (const file of all.filter(file => /\.(ya?ml|json|txt|png|jpe?g|webp|gif)$/i.test(file))) {
    const output = path.join(destination, file);
    await mkdir(path.dirname(output), { recursive: true });
    await copyFile(path.join(docsRoot, file), output);
  }
  await writeFile(path.join(target, 'reference', 'docs-manifest.json'), JSON.stringify(items.map(({ file, title, group }) => ({ title, group, url: publicPath(file) }))));
  return items.length;
}
