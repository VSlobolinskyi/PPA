import { act, cleanup, renderHook } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { CustomerItem } from './customers';
import { useApiRead } from './useApiRead';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  vi.useFakeTimers();
  vi.stubGlobal('fetch', fetchMock);
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

function answer(status: number, body?: unknown, headers?: Record<string, string>): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), { status, headers });
}

/** Lets pending promises settle and moves the fake clock on by `ms`, inside React's act. */
async function advance(ms: number): Promise<void> {
  await act(async () => {
    await vi.advanceTimersByTimeAsync(ms);
  });
}

/** A fetch that never answers until its request is aborted, and records each request's signal. */
function pendingUntilAborted(signals: AbortSignal[]): typeof fetch {
  return (_input, init) =>
    new Promise<Response>((_resolve, reject) => {
      const signal = init?.signal;
      if (signal) {
        signals.push(signal);
        signal.addEventListener('abort', () => reject(new DOMException('The operation was aborted.', 'AbortError')));
      }
    });
}

const path = '/t/acme/customers';
const customers: CustomerItem[] = [
  { id: '0b7e7c1e-3f4a-4c55-9a51-2d3c1f0e9a10', code: 'C-001', name: 'Example Customer One' },
];

describe('useApiRead', () => {
  test('a 200 gives ok with its typed body', async () => {
    fetchMock.mockResolvedValueOnce(answer(200, customers));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    expect(result.current.state).toEqual({ kind: 'loading' });
    await advance(0);

    expect(result.current.state).toEqual({ kind: 'ok', body: customers });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  test('a null path sends nothing and is loading, until it names something to read', async () => {
    fetchMock.mockResolvedValueOnce(answer(200, customers));

    const { result, rerender } = renderHook(({ read }) => useApiRead<CustomerItem[]>(read), {
      initialProps: { read: null as string | null },
    });
    await advance(60_000);
    expect(result.current.state).toEqual({ kind: 'loading' });
    expect(fetchMock).not.toHaveBeenCalled();

    rerender({ read: path });
    await advance(0);
    expect(result.current.state).toEqual({ kind: 'ok', body: customers });
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  test('a 503 with Retry-After 30 gives waking, waits 30 seconds, sends again by itself, then shows the 200', async () => {
    fetchMock
      .mockResolvedValueOnce(answer(503, { title: 'The database is unavailable' }, { 'Retry-After': '30' }))
      .mockResolvedValueOnce(answer(200, customers));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(result.current.state).toEqual({ kind: 'waking', retryAfterSeconds: 30 });
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await advance(29_999);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(result.current.state.kind).toBe('waking');

    await advance(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(result.current.state).toEqual({ kind: 'ok', body: customers });
    expect(result.current.waitedSeconds).toBe(30);
  });

  test('a 503 without Retry-After waits 30 seconds before sending again', async () => {
    fetchMock.mockResolvedValueOnce(answer(503)).mockResolvedValueOnce(answer(200, customers));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(result.current.state).toEqual({ kind: 'waking', retryAfterSeconds: 30 });

    await advance(29_999);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    await advance(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(result.current.state.kind).toBe('ok');
  });

  test('a 429 with Retry-After 60 gives limited, waits 60 seconds and sends again', async () => {
    fetchMock
      .mockResolvedValueOnce(answer(429, undefined, { 'Retry-After': '60' }))
      .mockResolvedValueOnce(answer(200, customers));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(result.current.state).toEqual({ kind: 'limited', retryAfterSeconds: 60 });

    await advance(59_999);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(result.current.state.kind).toBe('limited');

    await advance(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(result.current.state).toEqual({ kind: 'ok', body: customers });
    expect(result.current.waitedSeconds).toBe(60);
  });

  test('a Retry-After past the cap waits the cap, an hour, before sending again', async () => {
    fetchMock
      .mockResolvedValueOnce(answer(503, undefined, { 'Retry-After': '99999999999' }))
      .mockResolvedValueOnce(answer(200, customers));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(result.current.state).toEqual({ kind: 'waking', retryAfterSeconds: 3600 });

    await advance(3_599_999);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    await advance(1);
    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(result.current.state.kind).toBe('ok');
    expect(result.current.waitedSeconds).toBe(3600);
  });

  test('successive 503s keep waiting and count the time waited', async () => {
    fetchMock.mockImplementation(() => Promise.resolve(answer(503, undefined, { 'Retry-After': '30' })));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    for (let wait = 1; wait <= 6; wait++) {
      await advance(30_000);
    }

    expect(fetchMock).toHaveBeenCalledTimes(7);
    expect(result.current.state.kind).toBe('waking');
    expect(result.current.waitedSeconds).toBe(180);
  });

  test('a 404 gives notFound', async () => {
    fetchMock.mockResolvedValueOnce(answer(404));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>('/t/nobody/customers'));
    await advance(0);

    expect(result.current.state).toEqual({ kind: 'notFound' });
  });

  test('a 500 gives error and is not sent again', async () => {
    fetchMock.mockResolvedValue(answer(500));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(result.current.state).toEqual({ kind: 'error', status: 500 });

    await advance(10 * 60_000);
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(result.current.state.kind).toBe('error');
  });

  test('a network failure gives error and is not sent again', async () => {
    fetchMock.mockRejectedValue(new TypeError('Failed to fetch'));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(result.current.state).toEqual({ kind: 'error' });

    await advance(10 * 60_000);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });

  test('retry after an error sends the read again', async () => {
    fetchMock.mockResolvedValueOnce(answer(500)).mockResolvedValueOnce(answer(200, customers));

    const { result } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(result.current.state.kind).toBe('error');

    act(() => result.current.retry());
    expect(result.current.state).toEqual({ kind: 'loading' });
    await advance(0);

    expect(fetchMock).toHaveBeenCalledTimes(2);
    expect(result.current.state).toEqual({ kind: 'ok', body: customers });
  });

  test('leaving the screen aborts its pending request', async () => {
    const signals: AbortSignal[] = [];
    fetchMock.mockImplementation(pendingUntilAborted(signals));

    const { result, unmount } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(signals).toHaveLength(1);
    expect(signals[0]?.aborted).toBe(false);

    unmount();
    await advance(0);

    expect(signals[0]?.aborted).toBe(true);
    expect(result.current.state).toEqual({ kind: 'loading' });
  });

  test('leaving the screen during a wait cancels the wait, and nothing is sent again', async () => {
    fetchMock.mockResolvedValue(answer(503, undefined, { 'Retry-After': '30' }));

    const { unmount } = renderHook(() => useApiRead<CustomerItem[]>(path));
    await advance(0);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    unmount();
    await advance(5 * 60_000);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(vi.getTimerCount()).toBe(0);
  });
});
