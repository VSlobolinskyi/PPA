/**
 * The page's one way to read the API: a GET with the browser's fetch and no custom header, so a read across origins is
 * a simple request that needs no preflight. Every answer is one of five kinds, and none of them throws.
 */
export type ApiAnswer<T> =
  /** 200, with the route's body. */
  | { kind: 'ok'; body: T }
  /** 503: the database is waking up (SPEC.md R4); the API says when to ask again. */
  | { kind: 'waking'; retryAfterSeconds: number }
  /** 429: this address has sent its share of requests for now (SPEC.md R5); the API says when to ask again. */
  | { kind: 'limited'; retryAfterSeconds: number }
  /** 404: no such tenant, or no such item in it. */
  | { kind: 'notFound' }
  /** Any other status, a body that is not JSON, or no answer at all. */
  | { kind: 'error'; status?: number };

/** R4's wait, used when a 503 or a 429 carries no `Retry-After` the page can read. */
export const defaultRetryAfterSeconds = 30;

/** The API's origin for a built page; empty, the page's own origin, as on the dev server behind its proxy. */
function apiOrigin(): string {
  return import.meta.env.VITE_API_ORIGIN ?? '';
}

/** `Retry-After` in whole seconds. A missing, empty, zero or non-numeric value (an HTTP date among them) reads as 30. */
export function readRetryAfter(value: string | null): number {
  const trimmed = value?.trim() ?? '';
  if (!/^\d+$/.test(trimmed)) {
    return defaultRetryAfterSeconds;
  }
  const seconds = Number(trimmed);
  return seconds > 0 ? seconds : defaultRetryAfterSeconds;
}

/**
 * Sends `GET` to the API's `path` (such as `/t/acme/customers`) and answers what came back. Aborting `signal` rejects
 * with the abort's error, so a caller that has gone away never receives an answer.
 */
export async function getJson<T>(path: string, signal?: AbortSignal): Promise<ApiAnswer<T>> {
  let response: Response;
  try {
    response = await fetch(`${apiOrigin()}${path}`, { signal });
  } catch (error) {
    if (signal?.aborted) {
      throw error;
    }
    return { kind: 'error' };
  }

  switch (response.status) {
    case 200:
      try {
        return { kind: 'ok', body: (await response.json()) as T };
      } catch (error) {
        if (signal?.aborted) {
          throw error;
        }
        return { kind: 'error', status: response.status };
      }
    case 503:
      return { kind: 'waking', retryAfterSeconds: readRetryAfter(response.headers.get('Retry-After')) };
    case 429:
      return { kind: 'limited', retryAfterSeconds: readRetryAfter(response.headers.get('Retry-After')) };
    case 404:
      return { kind: 'notFound' };
    default:
      return { kind: 'error', status: response.status };
  }
}
