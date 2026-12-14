# PPA settlement

A multi-tenant corporate-PPA settlement service: it allocates a solar plant's half-hourly output across a buyer's
sites, prices it, adds Japanese consumption tax and issues immutable invoices. A simplified learning model built from
public sources, with synthetic data; not a production billing system.

Status: in progress. The domain rules are in `SPEC.md`, approved. The code holds the EF Core model of its records
with the first migration, the tenant taken from the route with a query filter on every tenant's records, the seed job
writing the reference data, the read routes `/health` and `/t/{key}/customers`, and the four commands' shape: each
command is in place and refuses with `NotYetBuilt` until its rules are written. The energy, money and invoice rules
follow.

## What it is, and what it is not

A retailer sits between a solar plant and a corporate buyer with several sites. Every month the service splits the
plant's half-hourly output across the buyer's sites, lets the retailer supply each site's shortfall, prices both, adds
consumption tax and issues one qualified invoice per buyer, which a person approves. Several retailers (tenants) share
one deployment, and no tenant reads another's records. The public deployment is read-only.

Out of scope, each a dated rate table, a market feed or another party's settlement rather than new logic in this core:
the renewable energy levy, wheeling and balancing charges, FIT and FIP premiums, wholesale-linked prices and
virtual-PPA settlement, imbalance, environmental certificates, meter-data ingestion, the settlement with the
generator, and payment. Simplified on purpose: one contract and one plant per customer, whole Wh, complete readings,
one tax rate, flat prices, corrections only as full reissues, no sign-in, synthetic parties. `SPEC.md` sections 1 and
11 give each item and its reason.

## How it is built

- **Stack:** .NET 10, ASP.NET Core with FastEndpoints, EF Core on SQL Server, xUnit v3 with FsCheck, Testcontainers.
- **Who did what:** Claude Code agents wrote the code and the documents, `SPEC.md` among them, from the owner's
  decisions. The owner set the rules, approved `SPEC.md`, and judged the work through independent agent reviews: an
  agent that did not write a change reviews it before it merges (`CONTRIBUTING.md`). Commits carry a
  `Co-Authored-By` trailer naming the agent.
- **Rules first:** `SPEC.md` holds every rule with its invariant, the bug it prevents, its test and its source. Where
  the code and `SPEC.md` disagree, the code is wrong, or `SPEC.md` changes first in its own pull request.

## Layout

| Path | What it holds |
|---|---|
| `src/PpaSettlement.Core` | Domain types: the JST half-hour and billing-month time model, enumerations |
| `src/PpaSettlement.Data` | The EF Core model and migrations, the four commands, the reference-data seed |
| `src/PpaSettlement.Api` | The read-only HTTP API: tenant routes, problem details, `/health` |
| `src/PpaSettlement.Seed` | The seed job's console entry point |
| `tests/PpaSettlement.Tests` | Tests without a database: unit, property, model conformance |
| `tests/PpaSettlement.IntegrationTests` | Tests against SQL Server in a container |
| `SPEC.md`, `CONTRIBUTING.md`, `AGENTS.md` | The rules; how changes land; the commands and layout for an agent |

## Build, test, seed

Requirements: the .NET SDK that `global.json` names (10.0.405 or a later patch), and Docker for the integration
tests.

```sh
dotnet restore PpaSettlement.slnx --locked-mode
dotnet build PpaSettlement.slnx --no-restore -warnaserror -p:ContinuousIntegrationBuild=true
dotnet test PpaSettlement.slnx                          # every test; the integration tests need Docker
dotnet test PpaSettlement.slnx --filter Kind=property   # one kind: unit, property, integration, model-conformance, ...
```

The seed job writes the reference data (tenants, customers, plants, contracts, sites, fixed ratios) once, to an empty
SQL Server 2022 database migrated to the latest migration. The connection string is read from the environment
variable `ConnectionStrings__Settlement`:

```sh
dotnet tool restore
dotnet ef database update --project src/PpaSettlement.Data --startup-project src/PpaSettlement.Data --connection "$ConnectionStrings__Settlement"
dotnet run --project src/PpaSettlement.Seed
```

On a database that already holds a tenant it writes nothing. `AGENTS.md` gives every command, with its exit codes.

## Testing

Wrong numbers often fail silently, so the tests are sorted into named kinds (unit, property, anchor, pinned run,
integration, isolation, model conformance), each test carrying its kind as an xUnit trait, and the CI test report
counts passes per kind. Anchors are worked by hand from the cited source, never with the code's formula; one pinned run
per tenant fixes the seed chain's outputs; the records in `SPEC.md` are checked against the EF Core model; and no test
reaches live state. The rule is `SPEC.md` section 10; `CONTRIBUTING.md`, "Testing", maps the kinds to their traits.

## Dates

| Milestone | Date |
|---|---|
| `SPEC.md` approved | 2026-12-11 |
| Live URL first works | not yet |
