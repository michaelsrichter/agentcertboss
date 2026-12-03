const button = document.querySelector('#theme');
let saved;
try { saved = localStorage.getItem('theme'); } catch { /* Storage can be disabled. */ }
let theme = saved === 'dark' || saved === 'light' ? saved :
  (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
function apply() {
  document.documentElement.dataset.theme = theme;
  button.textContent = theme === 'dark' ? 'Light mode' : 'Dark mode';
  button.setAttribute('aria-label', `Switch to ${theme === 'dark' ? 'light' : 'dark'} mode`);
}
apply();
button.addEventListener('click', () => {
  theme = theme === 'dark' ? 'light' : 'dark';
  try { localStorage.setItem('theme', theme); } catch { /* The switch still works without storage. */ }
  apply();
});
for (const link of document.querySelectorAll('.docs-sidebar a')) {
  if (new URL(link.href).pathname === location.pathname) link.setAttribute('aria-current', 'page');
}
