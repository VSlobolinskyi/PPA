import { useCallback, useEffect, useState } from 'react';
import { getJson, type ApiAnswer } from './client';

/** What a screen shows for one read: nothing yet, or the latest answer. */
export type ReadState<T> = { kind: 'loading' } | ApiAnswer<T>;

export interface ApiRead<T> {
  state: ReadState<T>;
  /** The seconds waited on 503s and 429s before the latest answer, so a screen can say more after a long wait. */
  waitedSeconds: number;
  /** Sends the read again, from the start: for a screen's retry button after an error. */
  retry: () => void;
}

interface Settled<T> {
  key: string;
  state: ApiAnswer<T>;
  waitedSeconds: number;
}

/**
 * Reads `path` for a screen. On `waking` (503) and `limited` (429) it waits the answer's `Retry-After` and sends again
 * by itself, so the screen shows a wait, never an error. On `error` it stops: the screen offers `retry`. When the
 * screen goes away, or `path` changes, the pending request and any wait are aborted. A null `path`, one that another
 * read has yet to name, sends nothing and is loading.
 */
export function useApiRead<T>(path: string | null): ApiRead<T> {
  const [attempt, setAttempt] = useState(0);
  const [settled, setSettled] = useState<Settled<T> | null>(null);
  const key = `${attempt}:${path}`;

  useEffect(() => {
    if (path === null) {
      return;
    }
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout> | undefined;
    let waitedSeconds = 0;

    const send = async (): Promise<void> => {
      let answer: ApiAnswer<T>;
      try {
        answer = await getJson<T>(path, controller.signal);
      } catch {
        return; // Aborted: the screen has gone away.
      }
      if (controller.signal.aborted) {
        return;
      }
      setSettled({ key, state: answer, waitedSeconds });
      if (answer.kind === 'waking' || answer.kind === 'limited') {
        const seconds = answer.retryAfterSeconds;
        timer = setTimeout(() => {
          waitedSeconds += seconds;
          void send();
        }, seconds * 1000);
      }
    };

    void send();
    return () => {
      controller.abort();
      clearTimeout(timer);
    };
  }, [key, path]);

  const retry = useCallback(() => setAttempt((current) => current + 1), []);
  const current = settled?.key === key ? settled : null;
  return {
    state: current?.state ?? { kind: 'loading' },
    waitedSeconds: current?.waitedSeconds ?? 0,
    retry,
  };
}
