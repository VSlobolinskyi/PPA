import type { ApiRead, ReadState } from './useApiRead';

/** What the whole shows while its reads differ: the first of these that any read is in. */
const order = ['notFound', 'error', 'waking', 'limited', 'loading'] as const;

/**
 * Several reads as one, for a screen with nothing to show until each has answered: `ok`, with every body by its read's
 * name, only when all are. Its retry sends again the reads that failed, and keeps the answers of the others.
 */
export function combineReads<T extends object>(reads: { [K in keyof T]: ApiRead<T[K]> }): ApiRead<T> {
  const entries = Object.entries<ApiRead<unknown>>(reads);
  const all = entries.map(([, read]) => read);
  const waitedSeconds = Math.max(...all.map((read) => read.waitedSeconds));
  const retry = () => {
    for (const read of all) {
      if (read.state.kind === 'error') {
        read.retry();
      }
    }
  };

  for (const kind of order) {
    const read = all.find(({ state }) => state.kind === kind);
    if (read) {
      // None of these kinds holds a body, so the state is the same whichever read it is from.
      return { state: read.state as Exclude<ReadState<T>, { kind: 'ok' }>, waitedSeconds, retry };
    }
  }
  const bodies = entries.map(([name, { state }]) => [name, state.kind === 'ok' ? state.body : undefined]);
  return { state: { kind: 'ok', body: Object.fromEntries(bodies) as T }, waitedSeconds, retry };
}
