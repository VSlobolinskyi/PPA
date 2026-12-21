import { cleanup, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import i18n, { payloads, type Language } from '../i18n';
import type { Key } from '../i18n/keys';
import { answer, renderAt, showPayloads } from '../test/page';
import { tableTextKeys, translateTableId } from './carbonText';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  vi.stubGlobal('fetch', fetchMock);
});

afterEach(async () => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  await showPayloads('en');
});

/** One Carbon text prop the page sets, its key, and how to read its value off the rendered screen. */
interface CarbonText {
  component: string;
  prop: string;
  key: Key;
  read: () => string | null | undefined;
}

/** Every Carbon text prop on the customers screen, the screen that shows the most of them. */
const customersScreenText: CarbonText[] = [
  {
    component: 'SkipToContent',
    prop: 'children',
    key: 'shell.skipToContent',
    read: () => document.querySelector('.cds--skip-to-content')?.textContent,
  },
  {
    component: 'ContentSwitcher',
    prop: 'aria-label',
    key: 'shell.languageSwitch',
    read: () => screen.getByRole('tablist').getAttribute('aria-label'),
  },
  {
    component: 'Breadcrumb',
    prop: 'aria-label',
    key: 'customers.breadcrumb',
    read: () => screen.getByRole('navigation').getAttribute('aria-label'),
  },
  ...Object.entries(tableTextKeys).map(
    ([id, key]): CarbonText => ({
      component: 'DataTable',
      prop: `translateWithId('${id}')`,
      key,
      read: () => translateTableId(i18n.t, id),
    }),
  ),
];

describe("Carbon's built-in strings come from the payloads", () => {
  test.each(['en', 'ja'] as const)('each text prop on the customers screen holds its %s payload value', async (language: Language) => {
    await showPayloads(language);
    fetchMock.mockResolvedValueOnce(answer(200, []));
    renderAt('/t/tenant-a/customers');
    await screen.findByRole('table');

    for (const { component, prop, key, read } of customersScreenText) {
      const value = payloads[language][key];
      expect(value, `${language}.json: ${key}`).toBeTruthy();
      expect(read(), `${component} ${prop}`).toBe(value);
    }
  });
});
