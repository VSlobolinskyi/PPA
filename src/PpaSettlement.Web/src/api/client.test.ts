import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { getJson, readRetryAfter } from './client';
import type { CustomerItem } from './customers';

const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  vi.stubGlobal('fetch', fetchMock);
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  vi.unstubAllEnvs();
});

function answer(status: number, body?: unknown, headers?: Record<string, string>): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), { status, headers });
}

const customers: CustomerItem[] = [
  { id: '0b7e7c1e-3f4a-4c55-9a51-2d3c1f0e9a10', code: 'C-001', name: 'Example Customer One' },
];

describe('getJson', () => {
  test('a 200 answers ok with its typed body', async () => {
    fetchMock.mockResolvedValueOnce(answer(200, customers));

    const result = await getJson<CustomerItem[]>('/t/acme/customers');

    expect(result).toEqual({ kind: 'ok', body: customers });
  });

  test('it sends a GET to the API origin and path with no custom header', async () => {
    vi.stubEnv('VITE_API_ORIGIN', 'https://api.example.test');
    fetchMock.mockResolvedValueOnce(answer(200, []));
    const controller = new AbortController();

    await getJson('/t/acme/customers', controller.signal);

    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(fetchMock).toHaveBeenCalledWith('https://api.example.test/t/acme/customers', { signal: controller.signal });
  });

  test('one trailing slash on the API origin is dropped', async () => {
    vi.stubEnv('VITE_API_ORIGIN', 'https://api.example.test/');
    fetchMock.mockResolvedValueOnce(answer(200, []));

    await getJson('/t/acme/customers');

    expect(fetchMock).toHaveBeenCalledWith('https://api.example.test/t/acme/customers', { signal: undefined });
  });

  test('a path that does not start with a single slash is not sent, and answers error', async () => {
    for (const path of ['//elsewhere.example/t/acme/customers', '/\\elsewhere.example/t', 't/acme/customers', '']) {
      expect(await getJson(path)).toEqual({ kind: 'error' });
    }

    expect(fetchMock).not.toHaveBeenCalled();
  });

  test('a 503 answers waking with its Retry-After seconds', async () => {
    fetchMock.mockResolvedValueOnce(answer(503, { title: 'The database is unavailable' }, { 'Retry-After': '30' }));

    expect(await getJson('/t/acme/customers')).toEqual({ kind: 'waking', retryAfterSeconds: 30 });
  });

  test('a 429 answers limited with its Retry-After seconds', async () => {
    fetchMock.mockResolvedValueOnce(answer(429, undefined, { 'Retry-After': '60' }));

    expect(await getJson('/t/acme/customers')).toEqual({ kind: 'limited', retryAfterSeconds: 60 });
  });

  test('a 404 answers notFound', async () => {
    fetchMock.mockResolvedValueOnce(answer(404));

    expect(await getJson('/t/nobody/customers')).toEqual({ kind: 'notFound' });
  });

  test('a 500 answers error with its status', async () => {
    fetchMock.mockResolvedValueOnce(answer(500));

    expect(await getJson('/t/acme/customers')).toEqual({ kind: 'error', status: 500 });
  });

  test('a network failure answers error', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'));

    expect(await getJson('/t/acme/customers')).toEqual({ kind: 'error' });
  });

  test('a 200 whose body is not JSON answers error', async () => {
    fetchMock.mockResolvedValueOnce(new Response('<html>', { status: 200 }));

    expect(await getJson('/t/acme/customers')).toEqual({ kind: 'error', status: 200 });
  });

  test('an aborted request rejects instead of answering', async () => {
    const controller = new AbortController();
    fetchMock.mockImplementationOnce(() => {
      controller.abort();
      return Promise.reject(new DOMException('The operation was aborted.', 'AbortError'));
    });

    await expect(getJson('/t/acme/customers', controller.signal)).rejects.toThrow('aborted');
  });
});

describe('readRetryAfter', () => {
  test('a missing or unreadable Retry-After reads as 30 seconds', () => {
    expect(readRetryAfter(null)).toBe(30);
    expect(readRetryAfter('')).toBe(30);
    expect(readRetryAfter('soon')).toBe(30);
    expect(readRetryAfter('0')).toBe(30);
    expect(readRetryAfter('-5')).toBe(30);
    expect(readRetryAfter('Wed, 21 Oct 2026 07:28:00 GMT')).toBe(30);
  });

  test('whole seconds are read as they are', () => {
    expect(readRetryAfter('60')).toBe(60);
    expect(readRetryAfter(' 45 ')).toBe(45);
  });
});
