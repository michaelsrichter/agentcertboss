export const escapeHtml = value => String(value ?? '').replace(/[&<>"']/g, char =>
  ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[char]);
export const isActive = record => !!record && ['issued', 'renewed'].includes(record.status) &&
  (!record.notBefore || new Date(record.notBefore).valueOf() <= Date.now()) &&
  new Date(record.notAfter).valueOf() > Date.now();
export function formatDate(value) {
  const date = new Date(value);
  return Number.isNaN(date.valueOf()) ? 'Unavailable' : date.toLocaleString();
}
export async function api(url, body) {
  const response = await fetch(url, body === undefined ? {} : {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body)
  });
  if (!response.ok) {
    const error = await response.json().catch(() => ({}));
    throw new Error(error.message || (response.status === 429 ? 'Too many requests. Wait one minute and try again.' :
      `Request failed (HTTP ${response.status}). Check sign-in and service health.`));
  }
  return response.json();
}
export function initializeShell(doc) {
  const win = doc.defaultView;
  const storageKey = `${doc.documentElement.dataset.app || 'certboss'}-theme`;
  let saved;
  try { saved = win.localStorage.getItem(storageKey); } catch { /* The theme control also works when storage is disabled. */ }
  const apply = choice => {
    const dark = choice === 'dark' || choice === 'auto' && !!win.matchMedia?.('(prefers-color-scheme: dark)').matches;
    if (choice === 'auto') delete doc.documentElement.dataset.theme;
    else doc.documentElement.dataset.theme = choice;
    const button = doc.querySelector('#theme');
    button.textContent = dark ? 'Light mode' : 'Dark mode';
    button.setAttribute('aria-label', `Switch to ${dark ? 'light' : 'dark'} mode`);
    button.title = button.getAttribute('aria-label');
    doc.querySelectorAll('[data-theme-choice]').forEach(chip => chip.setAttribute('aria-pressed', String(chip.dataset.themeChoice === choice)));
    try { if (choice === 'auto') win.localStorage.removeItem(storageKey); else win.localStorage.setItem(storageKey, choice); } catch { /* No stored choice is needed to change this page. */ }
  };
  apply(['light', 'dark'].includes(saved) ? saved : 'auto');
  doc.querySelector('#theme').onclick = () => apply(
    doc.documentElement.dataset.theme === 'dark' || !doc.documentElement.dataset.theme && win.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'light' : 'dark');
  doc.querySelectorAll('[data-theme-choice]').forEach(chip => { chip.onclick = () => apply(chip.dataset.themeChoice); });
  doc.querySelectorAll('[data-route]').forEach(link => {
    if (link.dataset.route === win.location.pathname) link.setAttribute('aria-current', 'page');
  });
}
export function renderBuild(build) {
  const h = escapeHtml;
  const date = new Date(build.builtAt);
  const days = Number.isNaN(date.valueOf()) ? null : Math.max(0, Math.floor((Date.now() - date.valueOf()) / 86400000));
  const commit = /^[a-f0-9]{40,64}$/.test(build.sourceCommit || '') ?
    `<a href="https://github.com/michaelsrichter/agentcertboss/commit/${h(build.sourceCommit)}">${h(build.sourceCommit.slice(0, 7))}</a>` : '';
  return `${h(build.revision)} ${commit} | ${h(build.message)} | Built ${h(build.builtAt)}. Last updated ${days ?? '?'} days ago — content current as of that date.`;
}
export async function loadBuild(doc) {
  try { doc.querySelector('#build').innerHTML = renderBuild(await api('/build.json')); }
  catch { doc.querySelector('#build').textContent = 'Build details unavailable. This is not a verified release.'; }
}
