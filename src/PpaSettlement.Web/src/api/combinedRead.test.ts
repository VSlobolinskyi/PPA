import { expect, test, vi } from 'vitest';
import { combineReads } from './combinedRead';
import type { ApiRead, ReadState } from './useApiRead';

function read<T>(state: ReadState<T>, waitedSeconds = 0): ApiRead<T> {
  return { state, waitedSeconds, retry: vi.fn() };
}

const ok = read({ kind: 'ok', body: 1 });
const loading = read({ kind: 'loading' });
const limited = read({ kind: 'limited', retryAfterSeconds: 60 });
const waking = read({ kind: 'waking', retryAfterSeconds: 30 });
const error = read({ kind: 'error', status: 500 });
const notFound = read({ kind: 'notFound' });

test('is ok, with every body by name, only when all reads are', () => {
  const all = combineReads<{ a: number; b: string }>({ a: read({ kind: 'ok', body: 1 }), b: read({ kind: 'ok', body: 'x' }) });
  expect(all.state).toEqual({ kind: 'ok', body: { a: 1, b: 'x' } });
});

test.each([
  ['loading', [ok, loading]],
  ['limited', [ok, loading, limited]],
  ['waking', [ok, loading, limited, waking]],
  ['error', [ok, loading, limited, waking, error]],
  ['notFound', [ok, loading, limited, waking, error, notFound]],
])('is %s when that is the first of the states any read is in', (kind, reads) => {
  const named = reads.map((one, index) => [`read${index}`, one] as const);
  expect(combineReads(Object.fromEntries(named)).state.kind).toBe(kind);
  expect(combineReads(Object.fromEntries(named.reverse())).state.kind).toBe(kind);
});

test('has waited as long as the read that waited most', () => {
  const [short, long] = [read({ kind: 'waking', retryAfterSeconds: 30 }, 30), read({ kind: 'waking', retryAfterSeconds: 30 }, 180)];
  expect(combineReads({ short, long }).waitedSeconds).toBe(180);
});

test('its retry sends again only the reads that failed', () => {
  const [answered, failed, pending] = [read({ kind: 'ok', body: 1 }), read({ kind: 'error' }), read({ kind: 'loading' })];
  combineReads({ answered, failed, pending }).retry();

  expect(failed.retry).toHaveBeenCalledTimes(1);
  expect(answered.retry).not.toHaveBeenCalled();
  expect(pending.retry).not.toHaveBeenCalled();
});
