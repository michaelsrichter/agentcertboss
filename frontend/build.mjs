import { mkdir, copyFile, writeFile, readFile, readdir, rm } from 'node:fs/promises';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { generateDocs } from './docs-build.mjs';

const root = path.dirname(fileURLToPath(import.meta.url));

export async function copyWebAssets(app, target) {
  const source = path.join(root, app === 'agent' ? 'agent' : 'src');
  // Each project gets its own complete output. Replacing it removes old unified
  // app routes and prevents agent-only code from leaking into the generic CA.
  await rm(target, { recursive: true, force: true });
  await mkdir(path.join(target, 'assets'), { recursive: true });
  await mkdir(path.join(target, 'shared'), { recursive: true });
  await mkdir(path.join(target, 'reference'), { recursive: true });
  for (const file of ['index.html', 'styles.css', 'icon.svg'])
    await copyFile(path.join(source, file), path.join(target, file));
  for (const file of (await readdir(source)).filter(file => file.endsWith('.mjs') && !file.startsWith('docs-')))
    await copyFile(path.join(source, file), path.join(target, 'assets', file));
  for (const file of await readdir(path.join(root, 'shared')))
    await copyFile(path.join(root, 'shared', file), path.join(target, 'shared', file));
  if (app === 'agent') await copyFile(path.join(root, 'src', 'styles.css'), path.join(target, 'base.css'));
  for (const file of ['docs.css', 'docs-ui.mjs'])
    await copyFile(path.join(root, 'src', file), path.join(target, 'reference', file));
}

export async function buildFrontends() {
  const git = args => execFileSync('git', args, { cwd: root, encoding: 'utf8' }).trim();
  const changed = git(['status', '--porcelain']);
  const build = {
    builtAt: new Date().toISOString(),
    sourceCommit: git(['rev-parse', 'HEAD']),
    revision: changed ? 'Local changes - not committed' : git(['rev-parse', '--short=7', 'HEAD']),
    message: changed ? 'Development build; not a published release' : git(['log', '-1', '--format=%s'])
  };
  for (const [app, project] of [['pki', 'AgentCertBoss.Api'], ['agent', 'CertificateAgent']]) {
    const target = path.resolve(root, '..', 'backend', project, 'wwwroot');
    await copyWebAssets(app, target);
    await writeFile(path.join(target, 'build.json'), JSON.stringify({ ...build, application: app }));
    const count = await generateDocs({
      docsRoot: path.resolve(root, '..', 'docs'), target,
      shell: await readFile(path.join(target, 'index.html'), 'utf8'), build
    });
    console.log(`${app}: built ${count} canonical docs pages and its separate app into ${project}\\wwwroot.`);
  }
}
if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await buildFrontends();
