// Light / dark theme, switched by one icon button ([data-theme-toggle]). The head script (_ThemeBoot) applies it before
// first paint; this module handles changes: saves to localStorage and a cookie (so the server can render the right
// theme) and syncs other tabs. Until someone picks a theme it follows the device ('system', not offered as a choice).
const root = document.documentElement;
const media = window.matchMedia('(prefers-color-scheme: dark)');

export const themePreference = () => root.dataset.themePref || 'system';

function apply(preference, animate) {
  const resolved = preference === 'system' ? (media.matches ? 'dark' : 'light') : preference;
  if (animate) {
    root.classList.add('theme-switching');
    window.setTimeout(() => root.classList.remove('theme-switching'), 200);
  }
  root.dataset.themePref = preference;
  root.dataset.theme = resolved;
  const meta = document.querySelector('meta[name="theme-color"]');
  meta?.setAttribute('content', meta.dataset[resolved]);
  document.querySelectorAll('[data-theme-toggle]').forEach(button => button.setAttribute('aria-pressed', String(resolved === 'dark')));
}

export function setTheme(preference) {
  if (!['light', 'dark'].includes(preference)) return;
  try {
    localStorage.setItem('theme', preference);
  } catch {
    // Private mode: the cookie still carries the choice.
  }
  document.cookie = `theme=${preference}; path=/; max-age=31536000; samesite=lax`;
  apply(preference, true);
}

export const toggleTheme = () => setTheme(root.dataset.theme === 'dark' ? 'light' : 'dark');

export function initTheme() {
  // Guest pages lock the light theme (data-theme-lock="true"): no device or other-tab changes. Razor renders a null
  // attribute value here as an empty attribute, so the layout always writes "true" or "false" and only "true" locks.
  if (root.dataset.themeLock === 'true') return;
  apply(themePreference(), false);
  media.addEventListener('change', () => {
    if (themePreference() === 'system') apply('system', true);
  });
  window.addEventListener('storage', event => {
    if (event.key === 'theme' && event.newValue) apply(event.newValue, true);
  });
  document.addEventListener('click', event => {
    if (event.target.closest('[data-theme-toggle]')) toggleTheme();
  });
}
