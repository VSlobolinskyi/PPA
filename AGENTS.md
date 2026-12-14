# AGENTS.md

The commands and the layout of this repository, for an agent new to it. The rules themselves are in `SPEC.md` and
`CONTRIBUTING.md`; this file points to them and does not restate them. Run every command from the repository's root.

## Layout

| Path | What it holds |
|---|---|
| `src/PpaSettlement.Core` | Domain types without dependencies: the JST half-hour and billing-month time model (`Time/`), enumerations |
| `src/PpaSettlement.Data` | The EF Core model (`Records.cs`, `SettlementDbContext.cs`), its migrations (`Migrations/`), the four commands (`Commands/`), the reference-data seed (`ReferenceDataSeed.cs`) |
| `src/PpaSettlement.Api` | The read-only HTTP API on FastEndpoints: the tenant from the route (`Tenancy/`), the request pipeline and problem details (`Pipeline/`), one folder per route |
| `src/PpaSettlement.Seed` | The seed job's console entry point |
| `tests/PpaSettlement.Tests` | Tests that need no database: unit, property, model conformance |
| `tests/PpaSettlement.IntegrationTests` | Tests against SQL Server in a container (Testcontainers), which need Docker; also two unit tests that start no container: `TestcontainersSetupTests` and the shared `EveryTestHasOneKind` |
| `tests/Shared` | Files compiled into both test projects: the list of test kinds and the test that every test has one, the `SPEC.md` section 2 parser, the expected 404 body, the repository root finder |
| `.github/` | The CI workflow (`workflows/ci.yml`), its per-kind test summary script (`scripts/`), the pull request template (`pull_request_template.md`) |
| `.githooks/` | The tracked git hooks: the leak scan at commit and push |
| `.husky/` | Two hook files that forward to `.githooks/`'s `pre-commit` and `pre-push` |
| `tools/git-leak-scan/` | The leak scan the hooks and CI run |
| `Directory.Packages.props` | Every package's exact version, set once |

## Commands

Requirements: the .NET SDK 10.0.405 or a later patch of the 10.0.4xx band (`global.json` rolls forward to the newest
one installed); Docker for the integration tests.

| Step | Command |
|---|---|
| Restore, locked | `dotnet restore PpaSettlement.slnx --locked-mode` |
| Build, as CI does | `dotnet build PpaSettlement.slnx --no-restore -warnaserror -p:ContinuousIntegrationBuild=true` |
| Check the formatting | `dotnet format PpaSettlement.slnx --verify-no-changes --no-restore` |
| Every test | `dotnet test PpaSettlement.slnx` |
| One kind of test | `dotnet test PpaSettlement.slnx --filter Kind=<kind>` |

The restore fails rather than rewrite a lock file. A plain `dotnet restore`, without `--locked-mode`, updates the lock
files: run it only when a package changes, and commit the lock files with the change. The format check exits non-zero
on any file `dotnet format` would change; `dotnet format PpaSettlement.slnx` fixes them.

### Tests by kind

Every test carries one xUnit trait `Kind`; `<kind>` above is its value, such as `unit` or `model-conformance`.
`CONTRIBUTING.md`, "Testing", lists the kinds, maps each to its name in `SPEC.md` section 10, and says which have
tests today. `dotnet test` runs on VSTest here, so `--filter` takes VSTest's syntax (`Kind=unit`). The integration
tests need Docker running.

### A migration

`dotnet ef` is a local tool, at the version the repository's tool manifest (`.config/dotnet-tools.json`) pins.
`src/PpaSettlement.Data` is both the migrations project and the startup project. The EF tools build the context
through its design-time factory, `SettlementDbContextFactory`, whose server is under the reserved `.invalid` domain,
so the tools connect to no database.

```sh
dotnet tool restore
dotnet ef migrations add <Name> --project src/PpaSettlement.Data --startup-project src/PpaSettlement.Data
```

A migration adds two files to `src/PpaSettlement.Data/Migrations/`, `<timestamp>_<Name>.cs` and
`<timestamp>_<Name>.Designer.cs`, and updates `SettlementDbContextModelSnapshot.cs`. To take back the last migration
before it is committed, delete its two files and restore the snapshot:

```sh
git restore -- src/PpaSettlement.Data/Migrations/SettlementDbContextModelSnapshot.cs
```

`dotnet ef migrations remove` is not the way back here: it cannot reach a database through the design-time factory,
so it needs `--force`, and it rewrites the snapshot in a different form.

The model must match `SPEC.md` section 2, which the `model-conformance` test checks. How `SPEC.md` itself changes is
its own rule, in its opening: "Where the two disagree, the code is wrong, or this document is changed first in its own
pull request."

### The database and the seed job

The seed job writes the reference data (tenants, customers, plants, contracts, sites, fixed ratios) to a SQL Server
2022 database that starts empty: step 2 creates it with no tables, and the migrations build them. On a database that
already holds a tenant it writes nothing. The migrations are applied the way CI applies them: one idempotent script, written
without a connection, applied with `sqlcmd`. No password goes on a command line.

Requirements: `sqlcmd`, the ODBC one from Microsoft's Command Line Utilities for SQL Server (version 16 or later; on
Linux the `mssql-tools18` package, which CI uses). It reads the password from the environment variable
`SQLCMDPASSWORD`. The seed job reads its connection string, in the form
`Server=<host>,<port>;Database=PpaSettlement;User Id=<login>;Password=<password>;TrustServerCertificate=True`, from
the environment variable `ConnectionStrings__Settlement`, the name the API reads too. Its value holds a password:
never commit it, print it or write it into a file.

1. Set both variables at a prompt that hides what is typed, never as a value on a command line. In bash, `export` is
   what hands a variable to the commands the shell runs; without it, `sqlcmd` and the seed job do not see it.

   ```bash
   read -rs -p 'Password for the login: ' SQLCMDPASSWORD && echo && export SQLCMDPASSWORD
   read -rs -p 'Connection string: ' ConnectionStrings__Settlement && echo && export ConnectionStrings__Settlement
   ```

   In PowerShell (5.1 and 7), a masked prompt; `$env:` variables reach the commands the shell runs:

   ```powershell
   $env:SQLCMDPASSWORD = [System.Net.NetworkCredential]::new('', (Read-Host -AsSecureString 'Password for the login')).Password
   $env:ConnectionStrings__Settlement = [System.Net.NetworkCredential]::new('', (Read-Host -AsSecureString 'Connection string')).Password
   ```

2. Create the database, write the script and apply it. `<server>` is `<host>,<port>` and `<login>` the SQL login, as
   in the connection string. `-C` trusts the server's certificate (a local container's is self-signed), `-b` stops on
   the first error, `-I` turns on quoted identifiers as EF's SQL needs, and `-x` leaves a `$(` in the SQL as text.

   ```sh
   sqlcmd -C -b -S <server> -U <login> -Q "CREATE DATABASE PpaSettlement"
   dotnet tool restore
   dotnet ef migrations script --idempotent --project src/PpaSettlement.Data --startup-project src/PpaSettlement.Data --output "${TMPDIR:-/tmp}/migrations.sql"
   sqlcmd -C -b -I -x -S <server> -U <login> -d PpaSettlement < "${TMPDIR:-/tmp}/migrations.sql"
   ```

   The bash form hands the script to `sqlcmd` on its input: Windows' `sqlcmd` reads a `/` in an `-i` path as the start
   of an option, so the path a Git Bash shell gives breaks there. In PowerShell, the last two lines are:

   ```powershell
   dotnet ef migrations script --idempotent --project src/PpaSettlement.Data --startup-project src/PpaSettlement.Data --output "$env:TEMP\migrations.sql"
   sqlcmd -C -b -I -x -S <server> -U <login> -d PpaSettlement -i "$env:TEMP\migrations.sql"
   ```

   The script is idempotent: applied again, it changes nothing.

3. Run the seed job:

   ```sh
   dotnet run --project src/PpaSettlement.Seed
   ```

   It exits 0 when it wrote the data or the database already holds a tenant, 1 on a failure (its message names the
   cause, never the connection string), and 2 when `ConnectionStrings__Settlement` is not set.

### The leak scan

Commits and pushes run the leak scan through the tracked hooks. A clone arms them once. The scan needs gitleaks on
`PATH` at the version `tools/git-leak-scan/config.json` pins; `--check` reports whether it is there and at that
version, and exits non-zero when it is not:

```sh
git config core.hooksPath .githooks
python tools/git-leak-scan/scan.py --check
```

## Where the rules are

- `SPEC.md`: the domain rules, each with its invariant, test and source; section 2 the records and the commands,
  section 8 every invariant with its test, section 10 the testing rule.
- `CONTRIBUTING.md`: branches, pull requests and how each merges ("Branches", "Pull requests"), the checks a merge
  needs ("What a merge needs"), versions and releases ("Versions"), the test kinds ("Testing") and third-party code
  ("Third-party code").
- `README.md`: what the service is and what it is not.
