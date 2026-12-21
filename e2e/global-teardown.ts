import { execFile } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { promisify } from 'node:util';
import { containerName, requestLimit, requestRecord, windowMilliseconds, type ApiRequest } from './run.ts';

const run = promisify(execFile);

/** The largest number of `times`, in milliseconds, that any one window holds. */
function mostInAWindow(times: number[]): number {
  return Math.max(0, ...times.map((start) => times.filter((t) => t >= start && t < start + windowMilliseconds).length));
}

/**
 * Removes the run's database, then checks the run's data requests against SPEC.md's rule R5: an error here fails the
 * run. Playwright calls it after a failed test and after a failed global setup too.
 */
export default async function globalTeardown(): Promise<void> {
  // The failed setup has removed the container already: `docker rm -f` of a missing one is then no failure.
  await run('docker', ['rm', '-f', '-v', containerName]).catch((error: unknown) => {
    if (!String(error).includes('No such container')) {
      throw error;
    }
  });

  const lines = existsSync(requestRecord) ? readFileSync(requestRecord, 'utf8').split('\n').filter(Boolean) : [];
  const requests = lines.map((line) => JSON.parse(line) as ApiRequest);
  const most = mostInAWindow(requests.map(({ time }) => time));
  const seconds = windowMilliseconds / 1000;
  console.log(
    `Data requests to the API: ${requests.length} in the run, at most ${most} in any ${seconds} seconds ` +
      `(fewer than ${requestLimit} allowed).`,
  );
  if (most >= requestLimit) {
    throw new Error(
      `The run sent ${most} data requests to the API in ${seconds} seconds; it must stay under ${requestLimit}.`,
    );
  }
}
