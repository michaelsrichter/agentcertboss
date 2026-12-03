import { mkdir, copyFile, writeFile, readFile, readdir } from 'node:fs/promises';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { generateDocs } from './docs-build.mjs';

const root = path.dirname(fileURLToPath(import.meta.url));
const target = path.resolve(root, '../backend/AgentCertBoss.Api/wwwroot');
await mkdir(target, { recursive: true });
await mkdir(path.join(target, 'reference'), { recursive: true });
const modules = (await readdir(path.join(root, 'src'))).filter(file => file.endsWith('.mjs'));
for (const file of ['index.html', 'styles.css', 'icon.svg', ...modules]) {
  await copyFile(path.join(root, 'src', file), path.join(target, file));
}
for (const [source, name] of [
  ['architecture/overview.md', 'architecture'],
  ['security/auth.md', 'authentication'],
  ['operations/known-issues.md', 'known-issues'],
  ['operations/web-demo.md', 'web-demo']
]) {
  await copyFile(path.resolve(root, '../docs', source), path.join(target, 'reference', `${name}.txt`));
}
const changed = execFileSync('git', ['status', '--porcelain'], { cwd: root, encoding: 'utf8' }).trim();
const commit = execFileSync('git', ['rev-parse', '--short=7', 'HEAD'], { cwd: root, encoding: 'utf8' }).trim();
const build = {
  builtAt: new Date().toISOString(),
  sourceCommit: execFileSync('git', ['rev-parse', 'HEAD'], { cwd: root, encoding: 'utf8' }).trim(),
  revision: changed ? 'Local changes - not committed' : commit,
  message: changed ? 'Development build; not a published release' :
    execFileSync('git', ['log', '-1', '--format=%s'], { cwd: root, encoding: 'utf8' }).trim()
};
await writeFile(path.join(target, 'build.json'), JSON.stringify(build));
for (const file of ['docs.css', 'docs-ui.mjs']) {
  await copyFile(path.join(root, 'src', file), path.join(target, 'reference', file));
}
const count = await generateDocs({
  docsRoot: path.resolve(root, '../docs'),
  target,
  shell: await readFile(path.join(root, 'src', 'index.html'), 'utf8'),
  build
});
console.log(`Published ${count} Markdown pages as formatted HTML.`);
console.log('Web assets built into the API wwwroot.');
