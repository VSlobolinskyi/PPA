import { appendFileSync, existsSync, mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { expect, test as base, type Request } from '@playwright/test';
import { apiOrigin, outputFolder, requestRecord, root, windowMilliseconds, type ApiRequest } from './run.ts';

export { expect };

/** The most data requests the specs send in one window: under rule R5's 30, with room for a page that sends again. */
const pacedRequests = 25;

/** The read one of the site's own pages sends, once a visit, to wake the database: tenant-a's customers. */
export const wakeUrl = `${apiOrigin}/t/tenant-a/customers`;

export interface ApiRequests {
  /** The data requests this test's pages have sent that the API answered, in the order they were sent. */
  sent: () => Promise<ApiRequest[]>;
}

interface Fixtures {
  /** Counts the test's data requests to the API. It runs for every test, whether or not the test names it. */
  apiRequests: ApiRequests;
  /** Waits until `count` more data requests keep the last 60 seconds' within the pace. Call it before sending them. */
  paceApi: (count: number) => Promise<void>;
  /** Opens one of the site's own pages as a visit's first, and waits for the API's answer to the read that wakes it. */
  openSite: (path: string) => Promise<void>;
}

/** Whether the request is one of the API's data routes, which SPEC.md's rule R5 limits; /health is not. */
function isDataRequest(request: Request): boolean {
  const url = new URL(request.url());
  return url.origin === apiOrigin && url.pathname.startsWith('/t/');
}

/** Every data request the run has recorded so far. */
function recorded(): ApiRequest[] {
  if (!existsSync(requestRecord)) {
    return [];
  }
  return readFileSync(requestRecord, 'utf8')
    .split('\n')
    .filter(Boolean)
    .map((line) => JSON.parse(line) as ApiRequest);
}

/**
 * The project's `test`, which every spec imports: it records each data request the test's context sends to the API, in
 * one file for the whole run, since rule R5 counts by client address and every request comes from this machine. A
 * request a route handler fulfilled never reached the API: its response has no server address, and it is not recorded.
 * One that got no response is recorded, since the API may have counted it. Requests outside the context (`request`,
 * `browser.newContext()`) are not seen here: the specs send none.
 */
export const test = base.extend<Fixtures>({
  apiRequests: [
    async ({ context }, use, testInfo) => {
      const sentAt = new Map<Request, number>();
      const mine: ApiRequest[] = [];
      const settling = new Set<Promise<void>>();

      const record = (request: Request) => {
        const time = sentAt.get(request);
        if (time === undefined) {
          return;
        }
        sentAt.delete(request);
        const entry = { time, path: new URL(request.url()).pathname, test: testInfo.titlePath.join(' > ') };
        mine.push(entry);
        mkdirSync(outputFolder, { recursive: true });
        appendFileSync(requestRecord, `${JSON.stringify(entry)}\n`);
      };

      context.on('request', (request) => {
        if (isDataRequest(request)) {
          sentAt.set(request, Date.now());
        }
      });
      context.on('requestfailed', record);
      context.on('response', (response) => {
        const request = response.request();
        if (!sentAt.has(request)) {
          return;
        }
        const settled = response.serverAddr().then(
          (address) => {
            if (address) {
              record(request);
            } else {
              sentAt.delete(request);
            }
          },
          () => record(request), // The page closed first: counted, as the API may have answered.
        );
        settling.add(settled);
        void settled.finally(() => settling.delete(settled));
      });

      const settle = () => Promise.all(settling);
      await use({
        sent: async () => {
          await settle();
          return [...mine].sort((a, b) => a.time - b.time);
        },
      });
      await settle();
      [...sentAt.keys()].forEach(record);
    },
    { auto: true },
  ],

  paceApi: async ({ apiRequests }, use, testInfo) => {
    await use(async (count) => {
      if (count > pacedRequests) {
        throw new Error(`paceApi takes at most ${pacedRequests} requests at a time: ${count}`);
      }
      await apiRequests.sent(); // Every answer so far is in the record.
      const recent = recorded()
        .map(({ time }) => time)
        .filter((time) => time > Date.now() - windowMilliseconds)
        .sort((a, b) => a - b);
      const excess = recent.length + count - pacedRequests;
      if (excess <= 0) {
        return;
      }
      // Until the oldest `excess` of them are out of the window. The wait is not the test's own time.
      const wait = Math.max(0, recent[excess - 1]! + windowMilliseconds - Date.now()) + 100;
      testInfo.setTimeout(testInfo.timeout + wait);
      await new Promise((resolve) => setTimeout(resolve, wait));
    });
  },

  openSite: async ({ page, paceApi }, use) => {
    await use(async (path) => {
      await paceApi(1);
      const answer = page.waitForResponse(wakeUrl);
      await page.goto(path);
      expect((await answer).status()).toBe(200);
    });
  },
});

/** The page's text in one of its languages, by key, read from the file the page is built with. */
export function pageText(language: 'en' | 'ja'): (key: string) => string {
  const file = path.join(root, 'src', 'PpaSettlement.Web', 'src', 'i18n', 'locales', `${language}.json`);
  const texts = JSON.parse(readFileSync(file, 'utf8')) as Record<string, string>;
  return (key) => {
    const text = texts[key];
    if (text === undefined) {
      throw new Error(`${language}.json has no key ${key}`);
    }
    return text;
  };
}
