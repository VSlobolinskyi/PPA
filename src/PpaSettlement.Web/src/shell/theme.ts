/** The page's two themes. */
export type Theme = 'light' | 'dark';

/** Where the reader's choice of theme is kept between visits. */
export const themeStorageKey = 'ppa-settlement.theme';

const darkSetting = '(prefers-color-scheme: dark)';

/** The reader's earlier choice, if the browser's storage holds one and can be read at all. */
function storedTheme(): Theme | undefined {
  try {
    const value = window.localStorage.getItem(themeStorageKey);
    return value === 'light' || value === 'dark' ? value : undefined;
  } catch {
    return undefined; // Storage blocked: the page starts from the system's setting instead.
  }
}

/** The system's setting as a media query list, or none where the browser has no `matchMedia`. */
function darkQuery(): MediaQueryList | undefined {
  return typeof window.matchMedia === 'function' ? window.matchMedia(darkSetting) : undefined;
}

// Read as the bundle loads, before React's first render, so the first screen is already in the reader's theme.
let choice = storedTheme();
const listeners = new Set<() => void>();

/** The theme on screen: the reader's choice, else the system's setting. */
export function currentTheme(): Theme {
  return choice ?? (darkQuery()?.matches ? 'dark' : 'light');
}

/**
 * The reader's choice of theme: shown at once, ahead of the system's setting, and kept for the next visit where the
 * browser's storage allows it.
 */
export function chooseTheme(theme: Theme): void {
  choice = theme;
  try {
    window.localStorage.setItem(themeStorageKey, theme);
  } catch {
    // Storage blocked: the choice holds for this visit, in memory.
  }
  listeners.forEach((listener) => listener());
}

/** Calls `onChange` when the reader chooses a theme or the system's setting changes, until the returned call. */
export function onThemeChange(onChange: () => void): () => void {
  const query = darkQuery();
  listeners.add(onChange);
  query?.addEventListener('change', onChange);
  return () => {
    listeners.delete(onChange);
    query?.removeEventListener('change', onChange);
  };
}
