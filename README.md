# PPA settlement

A multi-tenant settlement service for corporate PPAs (power purchase agreements): it allocates a solar plant's
half-hourly output across a buyer's sites, prices it, adds Japanese consumption tax and issues immutable invoices. A
simplified learning model built from public sources, with synthetic data; not a production billing system.

**Live:** the site, **https://ambitious-dune-0d7bcff00.6.azurestaticapps.net**. Four pages, Home, Features, How it works
and About, explain the service on one settled month, and "Open the demo" leads to that month's records, read from the
live API. In English and Japanese, light and dark.

**Status:** complete. Every rule in `SPEC.md` is built, and each names the tests that check it, all of them in this
repository. For each tenant, the service settles a month, drafts the invoice and issues it on approval. An issued
invoice is corrected by a new one, which leaves the first unchanged. Claude Code agents wrote the code and the
documents from the owner's decisions ("How it is built", below).

## The live demo and its API

The demo shows, for each of two retailers, the tenants `tenant-a` and `tenant-b`: the customers, a customer's invoices
of a month, an invoice, what a correction changed, and the settlement run an invoice prices. The four pages in front of
it take their figures from files built into the site, so they are whole while the API or its database is not answering.

The API answers at **https://app-ppa-4l2dy2vkzm4ok.azurewebsites.net**, read-only. The site and the API are deployed
from `main`. The database holds the seed's chain for each tenant: November 2026's invoice, issued and then superseded
by its issued correction, with the run each one prices. The API's routes walk it, each id from the answer before:

- `/t/tenant-a/customers`
- `/t/tenant-a/customers/{id}/invoices?month=2026-11`
- `/t/tenant-a/invoices/{id}`
- `/t/tenant-a/runs/{id}`

`/health` reads no database. Each client address may send the data routes, those under `/t/`, 30 requests in each 60
seconds; past that they answer 429 (`SPEC.md` rule R5).

The free database pauses when idle: after about 20 idle minutes, measured on 2026-12-16, while its configured delay
reads 60. A data request ends that pause, and a visit that opens on one of the four pages sends one, so the demo is
waking before the reader opens it. While the database resumes, a data route retries for at most 20 seconds, then
answers 503 with `Retry-After: 30` (`SPEC.md` rule R4), and the same request about a minute later answers 200. A
different pause comes if the month's free allowance runs out: the database then stays paused until the next calendar
month, no request ends it, and the data routes answer the same 503 (`docs/deployment.md`, "The cold start").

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

- **Stack:** .NET 10, ASP.NET Core with FastEndpoints, EF Core on SQL Server, OpenTelemetry to Application Insights,
  xUnit v3 with FsCheck, Testcontainers. The page: TypeScript, React with Carbon React, React Router, react-i18next,
  Vite, and Vitest. The end-to-end tests: Playwright.
- **Hosting:** Azure, the API in Japan West: its container on App Service's free F1 plan, the Azure SQL Database free
  tier signed in to by the app's managed identity, and a Log Analytics workspace with Application Insights, under
  their free allowance. The API sends its traces, metrics and logs there through OpenTelemetry when the platform gives
  it the connection string, never a query string or SQL parameter value, and the workspace holds one saved query,
  requests per route per hour. App Service's health check calls `/health`, which reads no database. A Key Vault in RBAC
  mode holds one demonstration value, not a secret the service needs: a new GUID generated at each deploy, so each
  deploy adds a new version of it and no file holds it. The app's managed identity holds only Key Vault Secrets User
  on that vault. App Service reads the value into the app setting `Demo__VaultValue` through a Key Vault reference,
  which the API reads as `Demo:VaultValue` (the same setting: `__` stands for `:` in an environment variable), and
  the API logs at start-up only whether it resolved, never the value. The deploy's refresh (step 8 of "What a deploy
  runs" in `docs/deployment.md`) has App Service resolve it once the app's role is in place; without it, App Service
  resolves it again at the app's next start, or within 24 hours. The page is hosted apart from the API, on a Static
  Web App on the Free plan in East Asia, the nearest region Static Web Apps offers (its static files are served
  globally); the same workflow builds it with the API's origin and uploads it after the API's smoke test, with a
  deployment token the deploy identity reads at run time and never stores. Its configuration serves every route the
  page, and puts `X-Robots-Tag: noindex` on every response beside a `robots.txt` that disallows everything. The
  hosting costs nothing a month beyond Key Vault's charge per operation, an estimated fraction of a cent a month at
  this use. Bicep describes the hosting (`infra/`), and GitHub Actions deploys every push to `main` through OIDC, with
  no stored password. `docs/deployment.md` gives each
  resource's cost, the one-time setup, the deploy's steps, the move to a new free-tier database by
  `.github/workflows/db-move.yml` ("Moving the database") and the first deploy's measurements.
- **Who did what:** Claude Code agents wrote the code and the documents, `SPEC.md` among them, from the owner's
  decisions. The owner set the rules, approved `SPEC.md`, and judged the work through independent agent reviews: every
  work and hotfix pull request is reviewed by an agent that did not write it before it merges (`CONTRIBUTING.md`,
  "What a merge needs"). Commits carry a `Co-Authored-By` trailer naming the agent.
- **Rules first:** `SPEC.md` holds every rule with its invariant, the bug it prevents, its test and its source. In its
  own words: "Where the code and this document disagree, the code is wrong or this document changes: a change to
  section 2's record tables lands in one pull request with the EF Core model, since rule R3's test fails a pull
  request whose record tables and model differ, and with its migration, since the deployment applies the migration
  and the integration tests fail when the model has changes no migration holds; any other rule change lands first, in
  its own pull request, ahead of the code that implements it."

## Layout

| Path | What it holds |
|---|---|
| `src/PpaSettlement.Core` | Domain types and rules: the JST half-hour and billing-month time model, the energy allocation rules (`Energy/`), the money rules of `SPEC.md` section 5 (`Money/`), enumerations |
| `src/PpaSettlement.Data` | The EF Core model (`Entities/`, one file per entity, and `SettlementDbContext.cs`), the four commands (`Commands/`), the reference-data seed and the seed's chain through the commands, the text of the demo month's file (`Seeding/`), the query for a run's per-site totals (`Queries/`), and how a connection waits for the free database to wake (`Resilience/`) |
| `src/PpaSettlement.Migrations` | The EF Core migrations, the model snapshot, the design-time factory the EF tools use, and `migrations.sql`, the committed idempotent SQL of every migration |
| `src/PpaSettlement.Api` | The read-only HTTP API: one folder per route under `Features/` (the tenant routes, `/health`, `/robots.txt`), and under `Infrastructure/` the tenant from the route, the request pipeline and problem details, the telemetry and the Key Vault check |
| `src/PpaSettlement.Seed` | The seed job's console entry point, which also writes the demo month's file from a seeded database |
| `src/PpaSettlement.Move` | The database move's copy job: every table copied to a new, empty database in foreign-key order, in one transaction, then each table's row count and SHA-256 compared on both sides |
| `src/PpaSettlement.Web` | The page, which is the whole site, its four front pages and the demo: its own Node project beside the .NET projects, with its own `package.json`, lock file (`package-lock.json`) and `.nvmrc`: Vite, React and TypeScript with Carbon React. In `src/screens/` its screens; in `src/demo/` the demo month's figures (`demo-month.json`, written by the seed job's console, never by hand) and the charts drawn from them; in `src/api/` the one way it reads the API, which waits out a 503 or a 429 and sends again by itself |
| `tests/PpaSettlement.Tests` | Tests without a database, in a folder per area |
| `tests/PpaSettlement.IntegrationTests` | Tests against SQL Server in a container, in a folder per area, with the fixtures they share in `Fixtures/` |
| `tests/PpaSettlement.Testing` | The class library both test projects reference: the test kinds and their check, the `SPEC.md` section 2 parser, and the database faults the wake-up tests inject |
| `e2e/` | The end-to-end tests, a Node project of its own with its own `package.json`, lock file (`package-lock.json`) and `.nvmrc`: Playwright reads the built page in Chromium, against the API on a seeded SQL Server in a container |
| `infra/` | The Azure hosting as Bicep: the web app on a free App Service plan, the free-tier SQL database, telemetry and its saved query, the Key Vault holding the demonstration value, and the page's Static Web App on the Free plan (`modules/page.bicep`), whose host name sets the web app's CORS origin |
| `tools/` | The scripts the workflows run, with their tests (`ci/`), and the leak scan the hooks and CI run (`git-leak-scan/`) |
| `Dockerfile` | The API's container image: the .NET SDK publishes `src/PpaSettlement.Api`, the ASP.NET Core runtime runs it as a non-root user on port 8080 |
| `.github/workflows/ci.yml` | The checks a merge needs, run on every pull request into the three long-lived branches, `development`, `integration` and `main`, and on every push to them: the build, the tests, the migrations' SQL, the leak scan, the Bicep, the workflows' lint, the image, the page (`web`) and the end-to-end tests of the built page against the API (`e2e`), and on a promotion that the head holds `main`'s commits |
| `.github/workflows/deploy.yml` | The deployment, run on every push to `main`: the image to GHCR, the Bicep, the migrations, the seed, a smoke test; then, in a job of its own with no Azure access, the page built with the API's origin, and in a third job the page uploaded to its Static Web App with a token read at run time and masked, and its own smoke test |
| `.github/workflows/db-move.yml` | The database move, run by hand on `main`: a new free-tier database, migrated, filled and compared by the copy job, the app switched to it and checked; switching back, and retiring the old database, as separate runs |
| `.githooks/` | The tracked git hooks: the leak scan at commit and push |
| `docs/` | `deployment.md`: the live service's resources and their cost, its telemetry and health check, the one-time setup, what a deploy runs, moving the database to a new one ("Moving the database"), the first deploy's measurements |
| `PpaSettlement.slnx`, `global.json`, `nuget.config`, `Directory.Build.props`, `Directory.Packages.props` | The solution and the build's settings: the .NET SDK version, nuget.org as the only package source, the properties every project shares (the target framework, the committed lock files), and every package's exact version |
| `LICENSE` | The MIT licence |
| `SPEC.md`, `CONTRIBUTING.md`, `AGENTS.md` | The rules; how changes land; the full layout and every command |

## Quick start

Requirements: the .NET SDK 10.0.405 or a later patch of the 10.0.4xx band (`global.json` rolls forward to the newest
one installed), and Docker for the integration tests and the end-to-end tests. Run from the repository's root:

```sh
dotnet restore PpaSettlement.slnx --locked-mode
dotnet build PpaSettlement.slnx --no-restore -warnaserror -p:ContinuousIntegrationBuild=true
dotnet test PpaSettlement.slnx
dotnet test PpaSettlement.slnx --filter Kind=<kind>
```

The seed job writes the reference data (tenants, customers, plants, contracts, sites, fixed ratios), then each
tenant's chain through the four commands (a month of readings, its settlement, invoice and approval, then one
corrected reading and the correction's run, invoice and approval), to a SQL Server 2022 database that the migrations
have built, and reads its connection string from the environment variable
`ConnectionStrings__Settlement`. Its value holds a password: never commit it, print it or write it into a file.
`AGENTS.md`, "The database and the seed job", gives the steps: setting the variables without typing a value on a
command line, applying the migrations with `sqlcmd`, then:

```sh
dotnet run --project src/PpaSettlement.Seed
```

The page needs Node at the version `src/PpaSettlement.Web/.nvmrc` names, 24.24.0 (its `package.json` accepts 24.22.0
or a later 24.x). Run from `src/PpaSettlement.Web`, with Carbon's install-time telemetry turned off:

```sh
export IBM_TELEMETRY_DISABLED=true
npm ci
npm run lint
npm run typecheck
npm test
VITE_API_ORIGIN=https://api.example.invalid npm run build
```

The build writes the API's origin, `VITE_API_ORIGIN`, into the page and its Content-Security-Policy, and fails
without it; `https://api.example.invalid` is CI's placeholder, which never resolves.

`npm run dev` serves the page and forwards the API's routes to the origin in the environment variable
`PPA_API_ORIGIN`; a browser's load of one of the page's own routes under `/t/` gets the page.

The end-to-end tests need the .NET SDK, Node and a running Docker. Run from the repository's root:

```sh
(cd src/PpaSettlement.Web && IBM_TELEMETRY_DISABLED=true npm ci)
cd e2e
npm ci
npx playwright install chromium
npm run e2e
```

`npx playwright install chromium` downloads the build of Chromium that the installed Playwright version names, so it
is run once for each version. `npm run e2e` starts the database, the API and the built page, runs the tests, and stops
all three.

## Testing

The rule is `SPEC.md` section 10. Wrong numbers often fail silently, so every test carries one named kind as an xUnit
trait: unit; property (FsCheck, generated inputs against an invariant); anchor (a worked example computed by hand);
pinned run (the seed job's full chain, its outputs pinned in a file); integration (SQL Server in a container);
isolation (the cross-tenant test); model conformance (`SPEC.md`'s records against the EF Core model). The CI test
report counts passes per kind. The rule asks for anchors worked by hand from the cited source, never with the
code's formula; one pinned run per tenant whose outputs change only in a pull request that says why; the records in
`SPEC.md` checked against the EF Core model; and no test reaching live state. The tests are of all seven
kinds. The isolation test, `CrossTenantLeak`, sends each tenant's data routes and commands every customer, invoice,
run, plant and site id of the other tenant on the seed job's whole chain, and expects the answers an id that does not
exist gets, and no changed row. `CONTRIBUTING.md`, "Testing", maps each kind to its trait value.

The page's unit tests are Vitest's, run by `npm test` in `src/PpaSettlement.Web`, outside section 10's kinds, which are
the service's. They stub `fetch` and run the waits on fake timers: a 503 waited out and sent again by itself, a 429's
wait, a 404, and an error that is not sent again. They check the front pages' figures and charts against the demo
month's file, which a pinned-run test compares with the seeded database, and that a visit wakes the database with one
read.

The end-to-end tests are Playwright's, run by `npm run e2e` in `e2e/`, outside section 10's kinds too. They open the
built page in Chromium, in English and in Japanese, against the API on a SQL Server in a container that the migrations
and the seed job have filled. They walk each tenant's chain, from its customers to a month's invoices, the correction
and its run, and compare its energy and yen figures with ones typed by hand; they also check that no view of the
chain is wider than a 360-pixel screen, and, with an answer the test makes up, the waits of a 503 and a 429 and an
error's retry. They open the four front pages too: each is whole with the API out of reach, in both languages and at
360 pixels, and sends the API nothing but the read that wakes the database; the ways between them and into the demo
work, and so do the theme switch and the notice shown while the database wakes.
