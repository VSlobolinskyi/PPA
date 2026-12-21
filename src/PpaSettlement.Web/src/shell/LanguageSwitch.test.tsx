import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import i18n from '../i18n';
import { initialLanguage, languageStorageKey } from '../i18n/language';
import { answer, renderAt, showTestText } from '../test/page';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(async () => {
  vi.stubGlobal('fetch', fetchMock);
  window.localStorage.clear();
  await showTestText();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  window.localStorage.clear();
});

/** Clicks one of the switch's two buttons and lets React render the change. */
async function choose(label: 'EN' | '日本語'): Promise<void> {
  await act(async () => {
    fireEvent.click(within(screen.getByRole('banner')).getByRole('tab', { name: label }));
  });
}

/** Makes every read and write of the browser's storage throw, as a browser that blocks it does. */
function blockStorage(): void {
  const blocked = () => {
    throw new DOMException('The operation is insecure.', 'SecurityError');
  };
  vi.spyOn(Storage.prototype, 'getItem').mockImplementation(blocked);
  vi.spyOn(Storage.prototype, 'setItem').mockImplementation(blocked);
}

describe('the language switch', () => {
  test('re-renders the loaded screen in the other language with no new request, and sets <html lang>', async () => {
    const customers = [{ id: '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60', code: 'C01', name: 'Sample Buyer A (synthetic)' }];
    fetchMock.mockResolvedValueOnce(answer(200, customers));
    renderAt('/t/tenant-a/customers');
    await screen.findByRole('table', { name: 'customers.title' });
    expect(document.documentElement.lang).toBe('en');

    await choose('日本語');

    expect(screen.getByRole('heading', { level: 1, name: 'customers.title (ja)' })).toBeTruthy();
    expect(screen.getByRole('columnheader', { name: 'customers.code (ja)' })).toBeTruthy();
    expect(screen.getByText('Sample Buyer A (synthetic)')).toBeTruthy();
    expect(screen.getByRole('tab', { name: '日本語' }).getAttribute('aria-selected')).toBe('true');
    expect(document.documentElement.lang).toBe('ja');
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await choose('EN');

    expect(screen.getByRole('heading', { level: 1, name: 'customers.title' })).toBeTruthy();
    expect(document.documentElement.lang).toBe('en');
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  test('keeps the product name in Latin script in Japanese', async () => {
    renderAt('/');
    await choose('日本語');

    expect(screen.getByRole('heading', { level: 1, name: 'start.title (ja)' })).toBeTruthy();
    expect(within(screen.getByRole('banner')).getByRole('link', { name: 'PPA settlement' })).toBeTruthy();
  });

  test('keeps the choice for the next visit, ahead of the browser’s language', async () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('en-US');
    renderAt('/');

    await choose('日本語');

    expect(window.localStorage.getItem(languageStorageKey)).toBe('ja');
    expect(initialLanguage()).toBe('ja');
  });

  test('still works when the browser blocks its storage', async () => {
    blockStorage();
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('en-US');
    expect(initialLanguage()).toBe('en');
    renderAt('/');

    await choose('日本語');

    expect(i18n.language).toBe('ja');
    expect(screen.getByRole('heading', { level: 1, name: 'start.title (ja)' })).toBeTruthy();
    expect(document.documentElement.lang).toBe('ja');
  });
});

describe('the language a visit starts in', () => {
  test.each([
    ['ja', 'ja'],
    ['ja-JP', 'ja'],
    ['JA-jp', 'ja'],
    ['en-US', 'en'],
    ['en-GB', 'en'],
    ['fr-FR', 'en'],
    ['jv', 'en'],
    ['', 'en'],
  ])('with nothing stored, the browser language %j starts in %s', (browser, expected) => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue(browser);

    expect(initialLanguage()).toBe(expected);
  });

  test('a stored value that names no language of the page is ignored', () => {
    window.localStorage.setItem(languageStorageKey, 'de');
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ja-JP');

    expect(initialLanguage()).toBe('ja');
  });
});
