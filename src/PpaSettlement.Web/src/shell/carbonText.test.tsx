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
    read: () => document.querySelector('.cds--breadcrumb')?.closest('nav')?.getAttribute('aria-label'),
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

const notificationIcon = () => document.querySelector('.cds--inline-notification__icon')?.getAttribute('aria-label');
const loadingIcon = () => document.querySelector('.cds--inline-loading title')?.textContent;

/** A read's state that shows Carbon text: the status that brings it, the title it shows, and its Carbon text props. */
interface StateText {
  status: number;
  title: Key;
  text: CarbonText[];
}

const stateText: StateText[] = [
  {
    status: 503,
    title: 'state.waking.title',
    text: [
      { component: 'InlineNotification', prop: 'statusIconDescription', key: 'state.icon.info', read: notificationIcon },
      { component: 'InlineLoading', prop: 'iconDescription', key: 'state.loadingIcon', read: loadingIcon },
    ],
  },
  {
    status: 429,
    title: 'state.limited.title',
    text: [
      { component: 'InlineNotification', prop: 'statusIconDescription', key: 'state.icon.warning', read: notificationIcon },
      { component: 'InlineLoading', prop: 'iconDescription', key: 'state.loadingIcon', read: loadingIcon },
    ],
  },
  {
    status: 500,
    title: 'state.error.title',
    text: [
      { component: 'InlineNotification', prop: 'statusIconDescription', key: 'state.icon.error', read: notificationIcon },
    ],
  },
];

describe("Carbon's built-in strings come from the payloads", () => {
  test.each(['en', 'ja'] as const)('each text prop in the states holds its %s payload value', async (language: Language) => {
    await showPayloads(language);

    for (const { status, title, text } of stateText) {
      fetchMock.mockResolvedValueOnce(answer(status, {}, { 'Retry-After': '30' }));
      renderAt('/t/tenant-a/customers');
      await screen.findByText(payloads[language][title]);

      for (const { component, prop, key, read } of text) {
        const value = payloads[language][key];
        expect(value, `${language}.json: ${key}`).toBeTruthy();
        expect(read(), `${component} ${prop} on a ${status}`).toBe(value);
      }
      cleanup();
    }
  });

  test.each(['en', 'ja'] as const)('each text prop on the customers screen holds its %s payload value', async (language: Language) => {
    await showPayloads(language);
    fetchMock.mockResolvedValueOnce(answer(200, []));
    renderAt('/t/tenant-a/customers');
    await screen.findByRole('table', { name: payloads[language]['customers.title'] });

    for (const { component, prop, key, read } of customersScreenText) {
      const value = payloads[language][key];
      expect(value, `${language}.json: ${key}`).toBeTruthy();
      expect(read(), `${component} ${prop}`).toBe(value);
    }
  });
});
