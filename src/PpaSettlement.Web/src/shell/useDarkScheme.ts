import { useLayoutEffect, useSyncExternalStore } from 'react';
import { currentTheme, onThemeChange } from './theme';

/**
 * Whether the page is dark: the reader's choice, else the system's setting, each followed while the page is open. The
 * browser's own parts, such as its scroll bars, are told the same.
 */
export function useDarkScheme(): boolean {
  const theme = useSyncExternalStore(onThemeChange, currentTheme);

  useLayoutEffect(() => {
    document.documentElement.style.colorScheme = theme;
  }, [theme]);

  return theme === 'dark';
}
