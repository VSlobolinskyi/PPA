import { useSyncExternalStore } from 'react';

const query = '(prefers-color-scheme: dark)';

/** The reader's system setting as a media query list, or none where the browser has no `matchMedia`. */
function darkQuery(): MediaQueryList | undefined {
  return typeof window.matchMedia === 'function' ? window.matchMedia(query) : undefined;
}

function subscribe(onChange: () => void): () => void {
  const list = darkQuery();
  list?.addEventListener('change', onChange);
  return () => list?.removeEventListener('change', onChange);
}

/** Whether the reader's system asks for a dark theme; it follows a change of the setting while the page is open. */
export function useDarkScheme(): boolean {
  return useSyncExternalStore(
    subscribe,
    () => darkQuery()?.matches ?? false,
    () => false,
  );
}
