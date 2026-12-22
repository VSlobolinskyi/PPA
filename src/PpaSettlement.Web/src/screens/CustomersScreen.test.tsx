import { act, cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { CustomerItem } from '../api/customers';
import { languages, payloads } from '../i18n';
import { answer, renderAt, showPayloads, showTestText } from '../test/page';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(async () => {
  vi.stubGlobal('fetch', fetchMock);
  await showTestText();
});

afterEach(async () => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  await showPayloads('en');
});

/** Lets the stubbed answers settle and React render them. */
async function settle(): Promise<void> {
  await act(async () => {
    await Promise.resolve();
  });
}

const customers: CustomerItem[] = [
  { id: '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60', code: 'C01', name: 'Sample Buyer A (synthetic)' },
  { id: '7a2e2d63-1e47-4d2f-8b54-2c3b4d5e6f71', code: 'C02', name: 'ｻﾝﾌﾟﾙ　バイヤーＢ（架空）' },
];

describe('the customers screen', () => {
  test("reads the tenant's customers and shows each code and name in the table", async () => {
    fetchMock.mockResolvedValueOnce(answer(200, customers));

    renderAt('/t/tenant-a/customers');
    await screen.findByRole('table', { name: 'customers.title' });

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls[0]?.[0]).toBe('/t/tenant-a/customers');

    const table = screen.getByRole('table', { name: 'customers.title' });
    const [head, ...rows] = within(table).getAllByRole('row');
    expect(within(head!).getAllByRole('columnheader').map((cell) => cell.textContent)).toEqual([
      'customers.code',
      'customers.name',
      'customers.invoices',
    ]);
    expect(rows.map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))).toEqual([
      ['C01', 'Sample Buyer A (synthetic)', 'customers.invoicesLink'],
      ['C02', 'ｻﾝﾌﾟﾙ　バイヤーＢ（架空）', 'customers.invoicesLink'],
    ]);
  });

  test("each customer has a link to its invoices of 2026-11", async () => {
    fetchMock.mockResolvedValueOnce(answer(200, customers));

    renderAt('/t/tenant-a/customers');
    const links = await screen.findAllByRole('link', { name: /^customers\.invoicesLink / });

    expect(links.map((link) => link.getAttribute('href'))).toEqual([
      '/t/tenant-a/customers/6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60/invoices?month=2026-11',
      '/t/tenant-a/customers/7a2e2d63-1e47-4d2f-8b54-2c3b4d5e6f71/invoices?month=2026-11',
    ]);
  });

  test.each(languages)("each link's name is its text, then its customer's name, in %s", async (language) => {
    await showPayloads(language);
    fetchMock.mockResolvedValueOnce(answer(200, customers));

    renderAt('/t/tenant-a/customers');
    await screen.findByRole('table', { name: payloads[language]['customers.title'] });

    const linkText = payloads[language]['customers.invoicesLink'];
    for (const { id, name } of customers) {
      const link = screen.getByRole('link', { name: `${linkText} ${name}` });
      expect(link.textContent).toBe(linkText);
      expect(link.getAttribute('href')).toContain(id);
    }
  });

  test.each([
    ['an object', { customers }],
    ['null', null],
    ['an id that is not a GUID', [{ id: '../runs', code: 'C01', name: 'A' }]],
    ['a customer without a name', [{ id: '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60', code: 'C01' }]],
  ])('a 200 whose body is not the list, %s, shows the error state', async (_, body) => {
    fetchMock.mockResolvedValueOnce(answer(200, body));

    renderAt('/t/tenant-a/customers');

    expect((await screen.findByRole('alert')).textContent).toContain('state.error.title');
    expect(screen.getByRole('button', { name: 'state.error.retry' })).toBeTruthy();
  });

  test('shows the tenant in the header and the breadcrumb, and the way back to the start', async () => {
    fetchMock.mockResolvedValueOnce(answer(200, customers));

    renderAt('/t/tenant-a/customers');
    await screen.findByRole('table', { name: 'customers.title' });

    expect(within(screen.getByRole('banner')).getByText('tenant-a')).toBeTruthy();
    const breadcrumb = screen.getByRole('navigation', { name: 'customers.breadcrumb' });
    expect(within(breadcrumb).getByRole('link', { name: 'customers.breadcrumbStart' }).getAttribute('href')).toBe('/');
    expect(within(breadcrumb).getByText('tenant-a')).toBeTruthy();
    expect(screen.getByRole('contentinfo').textContent).toContain('shell.synthetic');
  });

  test('a tenant with no customers shows the table with one line saying so', async () => {
    fetchMock.mockResolvedValueOnce(answer(200, []));

    renderAt('/t/tenant-b/customers');
    const table = await screen.findByRole('table', { name: 'customers.title' });

    expect(within(table).getByText('customers.empty')).toBeTruthy();
  });

  test('a tenant the API does not know turns not found with the header kept, and the focus in it', async () => {
    let send: (response: Response) => void = () => {};
    fetchMock.mockReturnValueOnce(new Promise((resolve) => (send = resolve)));

    renderAt('/t/tenant-z/customers');
    const button = screen.getByRole('tab', { name: 'EN' });
    button.focus();
    expect(document.activeElement).toBe(button);

    send(answer(404));
    await screen.findByRole('heading', { level: 1, name: 'notFound.title' });

    expect(button.isConnected).toBe(true);
    expect(document.activeElement).toBe(button);
  });

  test('a path segment that cannot be a tenant key is not found, with no request', async () => {
    renderAt('/t/no%20such/customers');
    await settle();

    expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
