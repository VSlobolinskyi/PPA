import path from 'node:path';

// What the config, the global setup and teardown and the fixture share about one run. The database's password is not
// here: playwright.config.ts makes it.

/** The repository's root. */
export const root = path.resolve(import.meta.dirname, '..');

/** A port from the environment variable `name`, or `fallback` when it is unset. */
function port(name: string, fallback: number): number {
  const value = process.env[name];
  if (!value) {
    return fallback;
  }
  const number = Number(value);
  if (!/^\d+$/.test(value) || number < 1 || number > 65535) {
    throw new Error(`${name} must be a port, 1 to 65535: ${value}`);
  }
  return number;
}

export const apiPort = port('E2E_API_PORT', 7450);
export const pagePort = port('E2E_PAGE_PORT', 7451);
export const databasePort = port('E2E_DB_PORT', 7452);

export const apiOrigin = `http://127.0.0.1:${apiPort}`;
export const pageOrigin = `http://127.0.0.1:${pagePort}`;

/** SQL Server 2022 CU28 GDR1, pinned by tag and digest: the image the integration tests and ci.yml name. */
export const databaseImage =
  'mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04' +
  '@sha256:aa8b3d8c1fcfbc2613c30c9f47df4cdb83cca7d1af3793809be23d9268dc8aff';

export const databaseName = 'PpaSettlement';

/** The seeded database's connection string. It holds the password: never print it or pass it as an argument. */
export function connectionString(password: string): string {
  return (
    `Server=127.0.0.1,${databasePort};Database=${databaseName};User ID=sa;` +
    `Password=${password};TrustServerCertificate=True`
  );
}

/**
 * The run's container. The first load names it and puts the name in the environment, so every later load of this
 * module in the run, in a worker too, reads the same one.
 */
export const containerName = (process.env.E2E_CONTAINER ??= `ppa-settlement-e2e-${process.pid}`);

/**
 * The options of a `dotnet run` of the project in `folder`, from the repository's root. On CI the job has built the
 * solution already, in the configuration `dotnet run` takes by default too, Debug, so that build runs as it is.
 */
export function dotnetRun(folder: string): string[] {
  return ['run', ...(process.env.CI ? ['--no-build'] : []), '--project', folder];
}

/**
 * Build settings for a `dotnet run` that has the connection string in its environment: no MSBuild node and no
 * compiler server stays behind after it, holding that environment.
 */
export const dotnetBuildEnvironment = {
  MSBUILDDISABLENODEREUSE: '1',
  UseSharedCompilation: 'false',
};

/** Playwright's output folder, which it empties at the start of a run. */
export const outputFolder = path.join(import.meta.dirname, 'test-results');

/** The run's data requests to the API, one JSON object a line, written by the fixture and read by the teardown. */
export const requestRecord = path.join(outputFolder, 'api-requests.jsonl');

/** One data request the API received: when it was sent, in milliseconds since 1970, its path, and the test's title. */
export interface ApiRequest {
  time: number;
  path: string;
  test: string;
}

/** SPEC.md rule R5: one client address may send this many data requests in a window. */
export const requestLimit = 30;

/** Rule R5's window. */
export const windowMilliseconds = 60_000;
