import { act, cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { CustomerItem } from '../api/customers';
import { answer, renderAt, showTestText } from '../test/page';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(async () => {
  vi.stubGlobal('fetch', fetchMock);
  await showTestText();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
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
    ]);
    expect(rows.map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))).toEqual([
      ['C01', 'Sample Buyer A (synthetic)'],
      ['C02', 'ｻﾝﾌﾟﾙ　バイヤーＢ（架空）'],
    ]);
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

  test('a path segment that cannot be a tenant key is not found, with no request', async () => {
    renderAt('/t/no%20such/customers');
    await settle();

    expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
