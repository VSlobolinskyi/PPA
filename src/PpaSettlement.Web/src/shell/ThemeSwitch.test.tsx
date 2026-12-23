import { act, cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import i18n from '../i18n';
import { showTestText } from '../test/page';

const storageKey = 'ppa-settlement.theme';

/** Stubs the system's setting, and gives what changes it, as the reader's system would. */
function stubSystem(dark: boolean): (dark: boolean) => void {
  const listeners = new Set<() => void>();
  const query = {
    matches: dark,
    addEventListener: (_: string, listener: () => void) => listeners.add(listener),
    removeEventListener: (_: string, listener: () => void) => listeners.delete(listener),
  };
  vi.stubGlobal('matchMedia', () => query);
  return (next) => {
    query.matches = next;
    act(() => listeners.forEach((listener) => listener()));
  };
}

/** Shows the switch as a new visit does: the theme's module is loaded afresh, and reads the storage again. */
async function visit(): Promise<void> {
  cleanup();
  vi.resetModules();
  const { ThemeSwitch } = await import('./ThemeSwitch');
  render(<ThemeSwitch />);
}

const themeSwitch = (name: string) => screen.getByRole('button', { name });
const shown = () => document.documentElement.style.colorScheme;

beforeEach(async () => {
  window.localStorage.clear();
  await showTestText();
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  window.localStorage.clear();
  document.documentElement.style.colorScheme = '';
});

describe('the theme switch', () => {
  test('with nothing stored the theme is the system’s, followed while the page is open, and nothing is stored', async () => {
    const turnSystem = stubSystem(true);
    await visit();
    expect(shown()).toBe('dark');
    expect(themeSwitch('shell.theme.toLight')).toBeTruthy();

    turnSystem(false);

    expect(shown()).toBe('light');
    expect(themeSwitch('shell.theme.toDark')).toBeTruthy();
    expect(window.localStorage.getItem(storageKey)).toBeNull();
  });

  test('a choice wins over the system, is stored, and holds on the next visit', async () => {
    const turnSystem = stubSystem(true);
    await visit();

    await userEvent.click(themeSwitch('shell.theme.toLight'));
    expect(shown()).toBe('light');
    expect(window.localStorage.getItem(storageKey)).toBe('light');

    turnSystem(false);
    turnSystem(true);
    expect(shown()).toBe('light');

    await visit();
    expect(shown()).toBe('light');
  });

  test('a stored value that names no theme is ignored', async () => {
    window.localStorage.setItem(storageKey, 'sepia');
    stubSystem(true);
    await visit();

    expect(shown()).toBe('dark');
  });

  test('still works when the browser blocks its storage, which only loses the choice', async () => {
    const blocked = () => {
      throw new DOMException('The operation is insecure.', 'SecurityError');
    };
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(blocked);
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(blocked);
    stubSystem(false);
    await visit();

    await userEvent.click(themeSwitch('shell.theme.toDark'));
    expect(shown()).toBe('dark');

    await visit();
    expect(shown()).toBe('light');
  });

  test('works from the keyboard and keeps the focus', async () => {
    stubSystem(false);
    await visit();

    await userEvent.tab();
    expect(document.activeElement).toBe(themeSwitch('shell.theme.toDark'));
    await userEvent.keyboard('{Enter}');
    expect(document.activeElement).toBe(themeSwitch('shell.theme.toLight'));
    await userEvent.keyboard(' ');
    expect(document.activeElement).toBe(themeSwitch('shell.theme.toDark'));
  });

  test('says what a press does in Japanese too', async () => {
    stubSystem(false);
    await visit();
    await act(() => i18n.changeLanguage('ja'));

    await userEvent.click(themeSwitch('shell.theme.toDark (ja)'));
    expect(themeSwitch('shell.theme.toLight (ja)')).toBeTruthy();
  });
});
