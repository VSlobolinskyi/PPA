import { execFile } from 'node:child_process';
import path from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { promisify } from 'node:util';
import {
  connectionString,
  containerName,
  databaseImage,
  databaseName,
  databasePort,
  dotnetBuildEnvironment,
  dotnetRun,
  root,
} from './run.ts';

const run = promisify(execFile);

/** How long SQL Server may take to answer after its container has started. */
const databaseStartMilliseconds = 180_000;

/**
 * The run's database: a SQL Server container published on 127.0.0.1 alone, the committed migrations applied to an
 * empty database, and the seed job run on it. A step that fails removes the container before it throws.
 */
export default async function globalSetup(): Promise<void> {
  const { E2E_SA_PASSWORD: password, ...environment } = process.env;
  if (!password) {
    throw new Error('E2E_SA_PASSWORD is not set: playwright.config.ts makes it.');
  }

  // Docker takes each password by its variable's name, never on a command line.
  const dockerEnvironment = { ...environment, MSSQL_SA_PASSWORD: password, SQLCMDPASSWORD: password };
  const docker = (...args: string[]) => run('docker', args, { env: dockerEnvironment });
  // -x leaves a `$(` in the script's SQL as text, not a sqlcmd variable.
  const sqlcmd = (...args: string[]) =>
    docker(
      ...['exec', '-e', 'SQLCMDPASSWORD', containerName, '/opt/mssql-tools18/bin/sqlcmd'],
      ...['-C', '-b', '-I', '-x', '-S', 'localhost', '-U', 'sa', ...args],
    );

  try {
    await docker(
      ...['run', '-d', '--name', containerName, '-e', 'ACCEPT_EULA=Y', '-e', 'MSSQL_SA_PASSWORD'],
      ...['-p', `127.0.0.1:${databasePort}:1433`, databaseImage],
    );

    const deadline = Date.now() + databaseStartMilliseconds;
    for (;;) {
      try {
        await sqlcmd('-Q', 'SELECT 1');
        break;
      } catch (error) {
        if (Date.now() > deadline) {
          throw new Error(`SQL Server did not answer within ${databaseStartMilliseconds / 1000} seconds.`, {
            cause: error,
          });
        }
        await delay(2000);
      }
    }

    await sqlcmd('-Q', `CREATE DATABASE ${databaseName}`);
    const migrations = path.join(root, 'src', 'PpaSettlement.Migrations', 'migrations.sql');
    await docker('cp', migrations, `${containerName}:/migrations.sql`);
    await sqlcmd('-d', databaseName, '-i', '/migrations.sql');

    await run('dotnet', dotnetRun('src/PpaSettlement.Seed'), {
      cwd: root,
      env: {
        ...environment,
        ...dotnetBuildEnvironment,
        ConnectionStrings__Settlement: connectionString(password),
      },
    });
  } catch (error) {
    await docker('rm', '-f', '-v', containerName).catch(() => undefined);
    throw error;
  }
}
