import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { CustomerItem } from '../api/customers';
import { answer, renderAt, showTestText } from '../test/page';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(async () => {
  vi.useFakeTimers();
  vi.stubGlobal('fetch', fetchMock);
  await showTestText();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

/** Lets pending promises settle and moves the fake clock on by `ms`, inside React's act. */
async function advance(ms: number): Promise<void> {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

const customers: CustomerItem[] = [
  { id: '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60', code: 'C01', name: 'Sample Buyer A (synthetic)' },
];

/** The API's 503 while the database wakes up: its Retry-After, title and detail as the API writes them. */
function databaseWaking(): Response {
  return answer(
    503,
    {
      type: 'https://tools.ietf.org/html/rfc9110#section-15.6.4',
      title: 'The database is unavailable',
      status: 503,
      detail:
        'The database is waking up, which takes about a minute; try again in 30 seconds. If its free monthly ' +
        'allowance is spent, it stays paused until the start of the next calendar month.',
    },
    { 'Retry-After': '30', 'Content-Type': 'application/problem+json' },
  );
}

/** The API's 429 past the per-address limit. */
function rateLimited(): Response {
  return answer(
    429,
    { title: 'Too many requests', status: 429 },
    { 'Retry-After': '60', 'Content-Type': 'application/problem+json' },
  );
}

/** The customers table, by its name: the loading skeleton is a table too, with none. */
function table(): HTMLElement | null {
  return screen.queryByRole('table', { name: 'customers.title' });
}

describe('the states of a read', () => {
  test('loading: a skeleton holds the table’s place until the answer comes', async () => {
    fetchMock.mockReturnValueOnce(new Promise<Response>(() => {}));

    const { container } = renderAt('/t/tenant-a/customers');
    await advance(0);

    expect(screen.getByRole('status').textContent).toContain('state.loading');
    expect(container.querySelector('.cds--skeleton')).not.toBeNull();
    expect(table()).toBeNull();
  });

  test('waking up: a 503 with Retry-After 30 shows the notice, then the table after 30 seconds, never an error', async () => {
    fetchMock.mockResolvedValueOnce(databaseWaking()).mockResolvedValueOnce(answer(200, customers));

    renderAt('/t/tenant-a/customers');
    await advance(0);

    expect(screen.getByText('state.waking.title')).toBeTruthy();
    expect(screen.getByText('state.waking.body')).toBeTruthy();
    expect(screen.getByText('state.waking.retrying')).toBeTruthy();
    expect(screen.queryByText('state.waking.paused')).toBeNull();
    expect(screen.queryByText('state.error.title')).toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();
    expect(table()).toBeNull();
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await advance(29_999);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await advance(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(screen.queryByText('state.waking.title')).toBeNull();
    expect(within(table()!).getByText('Sample Buyer A (synthetic)')).toBeTruthy();
  });

  test('waking up for about 3 minutes: after six 30-second waits the notice adds the monthly pause', async () => {
    fetchMock.mockImplementation(() => Promise.resolve(databaseWaking()));

    renderAt('/t/tenant-a/customers');
    await advance(0);
    await advance(5 * 30_000);

    expect(fetchMock).toHaveBeenCalledTimes(6);
    expect(screen.getByText('state.waking.title')).toBeTruthy();
    expect(screen.queryByText('state.waking.paused')).toBeNull();

    await advance(30_000);

    expect(fetchMock).toHaveBeenCalledTimes(7);
    expect(screen.getByText('state.waking.title')).toBeTruthy();
    expect(screen.getByText('state.waking.paused')).toBeTruthy();
    expect(screen.queryByText('state.error.title')).toBeNull();

    await advance(30_000);
    expect(fetchMock).toHaveBeenCalledTimes(8);
  });

  test('rate-limited: a 429 shows a quiet warning, waits its Retry-After, then shows the table', async () => {
    fetchMock.mockResolvedValueOnce(rateLimited()).mockResolvedValueOnce(answer(200, customers));

    const { container } = renderAt('/t/tenant-a/customers');
    await advance(0);

    expect(screen.getByText('state.limited.title')).toBeTruthy();
    expect(screen.getByText('state.limited.body')).toBeTruthy();
    expect(screen.getByText('state.limited.waiting')).toBeTruthy();
    expect(container.querySelector('.cds--inline-notification--warning')).not.toBeNull();
    expect(screen.queryByRole('alert')).toBeNull();

    await advance(59_999);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await advance(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(screen.queryByText('state.limited.title')).toBeNull();
    expect(within(table()!).getByText('C01')).toBeTruthy();
  });

  test('not found: a tenant the API answers 404 shows not found, its name gone from the page', async () => {
    fetchMock.mockResolvedValueOnce(answer(404, { title: 'Not Found', status: 404 }));

    renderAt('/t/tenant-z/customers');
    const breadcrumb = { name: 'customers.breadcrumb' };
    expect(within(screen.getByRole('navigation', breadcrumb)).getByText('tenant-z')).toBeTruthy();
    await advance(0);

    expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
    expect(screen.getByRole('link', { name: 'notFound.back' }).getAttribute('href')).toBe('/');
    expect(screen.queryByText('tenant-z')).toBeNull();
    expect(screen.queryByRole('navigation', breadcrumb)).toBeNull();

    await advance(60_000);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  test.each([
    ['a 500', () => Promise.resolve(answer(500, { title: 'An error occurred', status: 500 }))],
    ['a network failure', () => Promise.reject(new TypeError('Failed to fetch'))],
  ])('error: %s shows an error with a retry button, which reads again', async (_name, failure) => {
    fetchMock.mockImplementationOnce(failure).mockResolvedValueOnce(answer(200, customers));

    renderAt('/t/tenant-a/customers');
    await advance(0);

    const notice = screen.getByRole('alert');
    const retry = screen.getByRole('button', { name: 'state.error.retry' });
    expect(within(notice).getByText('state.error.title')).toBeTruthy();
    expect(within(notice).getByText('state.error.body')).toBeTruthy();
    expect(table()).toBeNull();

    await advance(60_000);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    fireEvent.click(retry);
    await advance(0);

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(screen.queryByRole('alert')).toBeNull();
    expect(within(table()!).getByText('C01')).toBeTruthy();
  });
});
