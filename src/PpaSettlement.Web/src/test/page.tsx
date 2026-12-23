import { render, screen, type RenderResult } from '@testing-library/react';
import { MemoryRouter, useLocation } from 'react-router';
import i18n, { languages, payloads, type Language } from '../i18n';
import { keys, placeholders, type Key } from '../i18n/keys';
import { AppRoutes } from '../routes/AppRoutes';

/**
 * The text the screens' tests read, whatever the locale files hold: in English each key is its own value, and in
 * Japanese each key with ` (ja)` after it, so a test can tell the two languages apart. A key that takes values shows
 * them after itself: `invoices.corrects` with the number A-1 reads `invoices.corrects A-1`.
 */
export function testText(language: Language, key: Key): string {
  const values = (placeholders[key] ?? []).map((name) => ` {{${name}}}`).join('');
  return `${key}${language === 'ja' ? ' (ja)' : ''}${values}`;
}

/** Puts the test text in place of both payloads and shows English. */
export async function showTestText(): Promise<void> {
  for (const language of languages) {
    const text = Object.fromEntries(keys.map((key) => [key, testText(language, key)]));
    i18n.addResourceBundle(language, 'translation', text, false, true);
  }
  await i18n.changeLanguage('en');
}

/** Puts the locale files' own payloads back in place and shows `language`. */
export async function showPayloads(language: Language): Promise<void> {
  for (const lang of languages) {
    i18n.addResourceBundle(lang, 'translation', payloads[lang], false, true);
  }
  await i18n.changeLanguage(language);
}

/** Shows the path and the query string the router is at, so a test can see where a link or a redirect went. */
export function PathProbe() {
  const { pathname, search } = useLocation();
  return (
    <>
      <div data-testid="path">{pathname}</div>
      <div data-testid="search">{search}</div>
    </>
  );
}

/** Renders the page's routes at `path`, in memory, with the path shown beside them. */
export function renderAt(path: string): RenderResult {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <AppRoutes />
      <PathProbe />
    </MemoryRouter>,
  );
}

/** The path the router is at now. */
export function currentPath(): string | null {
  return screen.getByTestId('path').textContent;
}

/** The query string the router is at now, with its `?`, or empty. */
export function currentSearch(): string | null {
  return screen.getByTestId('search').textContent;
}

/** An HTTP answer with a JSON body, for a stubbed `fetch`. */
export function answer(status: number, body?: unknown, headers?: Record<string, string>): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), { status, headers });
}
