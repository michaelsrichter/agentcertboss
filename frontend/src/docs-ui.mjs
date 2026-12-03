import { initializeShell } from '../shared/common.mjs';
initializeShell(document);
for (const link of document.querySelectorAll('.docs-sidebar a')) {
  if (new URL(link.href).pathname === location.pathname) link.setAttribute('aria-current', 'page');
}
