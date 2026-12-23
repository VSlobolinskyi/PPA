import { act, cleanup, render, screen, waitFor } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { CustomerInvoiceItem } from '../api/invoices';
import { AppRoutes } from '../routes/AppRoutes';
import { answer, currentPath, renderAt, showTestText } from '../test/page';
import { customerId, firstInvoice, listed, secondInvoice } from '../test/seededPair';

const screenPath = `/t/tenant-a/customers/${customerId}/current-invoice`;
const monthPath = (month: string) => `/t/tenant-a/customers/${customerId}/invoices?month=${month}`;
const currentPathOf = `/t/tenant-a/invoices/${secondInvoice.id}`;

const fetchMock = vi.fn<typeof fetch>();

beforeEach(async () => {
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReturnValue(new Promise<Response>(() => {}));
  await showTestText();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

const requests = () => fetchMock.mock.calls.map(([input]) => String(input));
const answerMonth = (...invoices: CustomerInvoiceItem[]) => fetchMock.mockResolvedValueOnce(answer(200, invoices));

describe("the way to a month's current invoice", () => {
  test('reads the month once and moves on to its issued invoice', async () => {
    answerMonth(listed(firstInvoice), listed(secondInvoice));
    renderAt(`${screenPath}?month=2026-11`);

    await waitFor(() => expect(currentPath()).toBe(currentPathOf));
    expect(requests()).toEqual([monthPath('2026-11'), currentPathOf]);
  });

  test('takes no place in the history: Back returns to the page before it', async () => {
    answerMonth(listed(firstInvoice), listed(secondInvoice));
    const router = createMemoryRouter([{ path: '*', element: <AppRoutes /> }], {
      initialEntries: ['/how-it-works', `${screenPath}?month=2026-11`],
    });
    render(<RouterProvider router={router} />);
    await waitFor(() => expect(router.state.location.pathname).toBe(currentPathOf));

    await act(() => router.navigate(-1));

    expect(router.state.location.pathname).toBe('/how-it-works');
  });

  test('an issued invoice stands while its correction is a draft', async () => {
    const draft = { ...listed(secondInvoice), id: firstInvoice.settlementRunId, status: 'draft' as const, issueDate: null };
    answerMonth({ ...listed(firstInvoice), status: 'issued' }, draft);
    renderAt(screenPath);

    await waitFor(() => expect(currentPath()).toBe(`/t/tenant-a/invoices/${firstInvoice.id}`));
  });

  test('says so when the month has no issued invoice, with the way to the month', async () => {
    answerMonth();
    renderAt(`${screenPath}?month=2026-10`);

    expect(await screen.findByRole('heading', { level: 1, name: 'currentInvoice.none.title' })).toBeTruthy();
    expect(screen.getByText('currentInvoice.none.body October 2026')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'run.back October 2026' }).getAttribute('href')).toBe(monthPath('2026-10'));
    expect(requests()).toEqual([monthPath('2026-10')]);
  });

  test('waits out a sleeping database, then moves on', async () => {
    vi.useFakeTimers();
    fetchMock.mockResolvedValueOnce(answer(503, undefined, { 'Retry-After': '30' }));
    answerMonth(listed(firstInvoice), listed(secondInvoice));
    renderAt(`${screenPath}?month=2026-11`);
    await act(() => vi.advanceTimersByTimeAsync(0));
    expect(screen.getByRole('heading', { level: 1, name: 'invoice.title' })).toBeTruthy();
    expect(screen.getByText('state.waking.title')).toBeTruthy();

    await act(() => vi.advanceTimersByTimeAsync(30_000));

    expect(currentPath()).toBe(currentPathOf);
  });

  test('a customer the API does not know is not found', async () => {
    fetchMock.mockResolvedValueOnce(answer(404));
    renderAt(`${screenPath}?month=2026-11`);

    expect(await screen.findByRole('heading', { name: 'notFound.title' })).toBeTruthy();
  });

  test.each([
    '/t/tenant-a/customers/C01/current-invoice',
    `${screenPath}?month=2026-13`,
    `/t/tenant a/customers/${customerId}/current-invoice`,
  ])('%s is not found, with no request', (path) => {
    renderAt(path);

    expect(screen.getByRole('heading', { name: 'notFound.title' })).toBeTruthy();
    expect(fetchMock).not.toHaveBeenCalled();
  });
});
