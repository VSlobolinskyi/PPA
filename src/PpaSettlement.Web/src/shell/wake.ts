import { getJson } from '../api/client';
import { demoPath } from '../routes/paths';
import { monthlyPauseAfterSeconds } from '../screens/ReadStates';

/** What a visit keeps in the browser's storage about its one read. */
export interface Visit {
  /** `started` and not `ended` is a read lost to a reload: it is sent again. */
  read: 'unsent' | 'started' | 'ended';
  /** Whether the notice is over for the visit: the reader closed it, or has opened a demo screen. */
  quiet: boolean;
}

/** Where a visit is kept: for as long as its tab is open, reloads included. */
export const visitStorageKey = 'ppa-settlement.wake';

/** The visit so far, if the browser's storage holds one and can be read at all. */
export function storedVisit(): Visit | undefined {
  try {
    const [read, notice] = (window.sessionStorage.getItem(visitStorageKey) ?? '').split(' ');
    return read === 'unsent' || read === 'started' || read === 'ended'
      ? { read, quiet: notice === 'quiet' }
      : undefined;
  } catch {
    return undefined; // Storage blocked: the visit is known until the page is reloaded.
  }
}

/** Keeps the visit for a reload, where the browser's storage allows it. */
export function storeVisit({ read, quiet }: Visit): void {
  try {
    window.sessionStorage.setItem(visitStorageKey, `${read} ${quiet ? 'quiet' : 'open'}`);
  } catch {
    // Storage blocked: the visit holds in memory, until a reload.
  }
}

/**
 * `started`: the read is sent. `waking`: the database is asleep, and the read will be sent again. `ready`: it has woken.
 * `ended`: the read is over with nothing to tell, since the database was awake, or did not wake in time, or the answer
 * was another one.
 */
export type WakeStep = 'started' | 'waking' | 'ready' | 'ended';

/**
 * Wakes the database with one read of the demo's first screen, sent once the tab is visible, and again only after a 503
 * and its `Retry-After`. It gives up where the next wait would pass the time after which a screen says the database may
 * be paused for the month. Calls `onStep` at each step, until the returned call stops it.
 */
export function wakeDatabase(onStep: (step: WakeStep) => void): () => void {
  const controller = new AbortController();
  let timer: ReturnType<typeof setTimeout> | undefined;
  let waitedSeconds = 0;

  const send = async (): Promise<void> => {
    const answer = await getJson(demoPath, controller.signal).catch(() => undefined);
    if (answer === undefined || controller.signal.aborted) {
      return; // Stopped.
    }
    if (answer.kind === 'waking' && waitedSeconds + answer.retryAfterSeconds <= monthlyPauseAfterSeconds) {
      waitedSeconds += answer.retryAfterSeconds;
      timer = setTimeout(() => void send(), answer.retryAfterSeconds * 1000);
      onStep('waking');
      return;
    }
    onStep(answer.kind === 'ok' && waitedSeconds > 0 ? 'ready' : 'ended');
  };

  const startOnceVisible = () => {
    if (document.visibilityState !== 'visible') {
      return;
    }
    document.removeEventListener('visibilitychange', startOnceVisible);
    onStep('started');
    void send();
  };

  document.addEventListener('visibilitychange', startOnceVisible);
  startOnceVisible();
  return () => {
    document.removeEventListener('visibilitychange', startOnceVisible);
    controller.abort();
    clearTimeout(timer);
  };
}
