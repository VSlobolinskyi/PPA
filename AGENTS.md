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
| `tests/PpaSettlement.IntegrationTests` | Tests against SQL Server in a container (Testcontainers); needs Docker |
| `tests/Shared` | Files compiled into both test projects: the list of test kinds and the test that every test has one, the `SPEC.md` section 2 parser, the expected 404 body, the repository root finder |
| `.github/` | The CI workflow (`workflows/ci.yml`), its per-kind test summary script (`scripts/`), the pull request template |
| `.githooks/` | The tracked git hooks: the leak scan at commit and push |
| `tools/git-leak-scan/` | The leak scan the hooks and CI run |
| `Directory.Packages.props` | Every package's exact version, set once |

## Commands

Requirements: the .NET SDK that `global.json` names (10.0.405 or a later patch); Docker for the integration tests.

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

Every test carries one xUnit trait `Kind` whose value is one of the kinds of `SPEC.md` section 10, lower case and
hyphenated: `unit`, `property`, `anchor`, `pinned-run`, `integration`, `isolation`, `model-conformance`. A test without
exactly one known kind fails the `unit` test `EveryTestHasOneKind`. The kinds with tests today:

```sh
dotnet test PpaSettlement.slnx --filter Kind=unit
dotnet test PpaSettlement.slnx --filter Kind=property
dotnet test PpaSettlement.slnx --filter Kind=model-conformance
dotnet test PpaSettlement.slnx --filter Kind=integration         # needs Docker
```

`anchor`, `pinned-run` and `isolation` have no tests yet; their filter runs none and exits 0. `CONTRIBUTING.md`,
"Testing", maps each trait value to its name in `SPEC.md`.

### A migration

`dotnet ef` is a local tool, at the version the repository's tool manifest (`.config/dotnet-tools.json`) pins.
`src/PpaSettlement.Data` is both the migrations project and the startup project: its design-time factory makes the
context and connects to nothing.

```sh
dotnet tool restore
dotnet ef migrations add <Name> --project src/PpaSettlement.Data --startup-project src/PpaSettlement.Data
```

A migration that changes the model changes `SPEC.md` section 2 in the same pull request: the `model-conformance` test
compares the two. To take back the last migration before it is committed, delete its two files and restore
`Migrations/SettlementDbContextModelSnapshot.cs` from git: `dotnet ef migrations remove` cannot check the database
from the design-time factory, so it needs `--force`, and it rewrites the snapshot in a different form.

### The seed job

The seed job writes the reference data (tenants, customers, plants, contracts, sites, fixed ratios) to an empty
SQL Server 2022 database migrated to the latest migration. It reads the connection string from the environment
variable `ConnectionStrings__Settlement`, the name the API reads too. Set the variable in the shell first. Its value
holds a password: never commit it, print it or write it into a file.

```sh
dotnet tool restore
dotnet ef database update --project src/PpaSettlement.Data --startup-project src/PpaSettlement.Data --connection "$ConnectionStrings__Settlement"
dotnet run --project src/PpaSettlement.Seed
```

In PowerShell, the migrate line passes `--connection "$env:ConnectionStrings__Settlement"`. The seed job exits 0 when
it wrote the data or the database already holds a tenant (then it writes nothing), 1 on a failure (its message names
the cause, never the connection string), and 2 when the variable is not set.

### The leak scan

Commits and pushes run the leak scan through the tracked hooks. A clone arms them once, and the scan needs gitleaks on
`PATH` at the version `tools/git-leak-scan/config.json` pins:

```sh
git config core.hooksPath .githooks
python tools/git-leak-scan/scan.py --check
```

## Where the rules are

- `SPEC.md`: the domain rules, each with its invariant, test and source; section 2 the records and the commands,
  section 8 every invariant with its test, section 10 the testing rule. Where the code and `SPEC.md` disagree, the code
  is wrong, or `SPEC.md` changes first in its own pull request.
- `CONTRIBUTING.md`: branches, pull requests and how each merges ("Branches", "Pull requests"), the checks a merge
  needs ("What a merge needs"), versions and releases ("Versions"), third-party code ("Third-party code") and the test
  kinds ("Testing").
- `README.md`: what the service is and what it is not.
