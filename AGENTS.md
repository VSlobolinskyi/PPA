# AGENTS.md

The commands and the layout of this repository, for an agent new to it. The rules themselves are in `SPEC.md` and
`CONTRIBUTING.md`; this file points to them and does not restate them. Run every command from the repository's root,
except the page's ("The page" below), which run in `src/PpaSettlement.Web`, and the end-to-end tests' ("The end-to-end
tests" below), which run in `e2e`.

## Layout

| Path | What it holds |
|---|---|
| `src/PpaSettlement.Core` | Domain types and rules without dependencies: the JST half-hour and billing-month time model (`Time/`), the energy allocation rules of `SPEC.md` section 4 (`Energy/`), the money rules of `SPEC.md` section 5 (`Money/`), enumerations |
| `src/PpaSettlement.Data` | The EF Core model (`Entities/`, one file per entity, and `SettlementDbContext.cs`), the four commands, the validation each runs first and their registration (`Commands/`), the reference-data seed (`Seeding/ReferenceDataSeed.cs`), the seed's chain through the commands (`Seeding/SeedChain.cs`), the text of the demo month's file, read from a seeded database (`Seeding/DemoMonth.cs`), and a test's scenario loader (`Seeding/ScenarioLoader.cs`), the one query for a run's per-site month totals, which the run route reads and the invoicing command prices (`Queries/RunSiteSums.cs`), and how the API and the seed job connect while the free database wakes (`Resilience/`: the retry policies and their reasons, the retrying execution strategy bounded by a time budget, and the helper that runs a transaction as one retriable unit) |
| `src/PpaSettlement.Migrations` | The EF Core migrations project, which is also the EF tools' startup project: the migrations and the model snapshot in the project's root, in the namespace `PpaSettlement.Migrations`, the design-time factory the tools build the context through (`SettlementDbContextFactory.cs`), and `migrations.sql`, the idempotent SQL of every migration, committed with the migration it holds; it references `src/PpaSettlement.Data`, where the model is. "A migration" below has the commands |
| `src/PpaSettlement.Api` | The read-only HTTP API on FastEndpoints, `Program.cs` its host. `Features/`: one folder per route, its endpoint in one file with its request, its handler and any validator, each request's properties bound as "A route's request" below says: the tenant's customers (`Features/Customers/`), a customer's invoices of a month (`Features/CustomerInvoices/`), an invoice (`Features/Invoices/`), a run (`Features/Runs/`), `/health` as an ASP.NET Core health check with one liveness check (`Features/Health/`) and `/robots.txt` (`Features/Robots/`). `Infrastructure/`: the tenant from the route and the tenants kept once a load has found them, loaded again until then (`Infrastructure/Tenancy/`); the request pipeline from route to handler through MediatR and its validation, problem details, the 503 of a database that did not answer in time, the `X-Robots-Tag: noindex` header, and the data routes' group with its per-address request limit and its CORS policy, which allows the one origin `Cors:PageOrigin` names, and none when it is unset: an https origin, or, in the Development environment alone, `http://127.0.0.1:<port>`, `http://localhost:<port>` or `http://[::1]:<port>`, any other value failing the start (`Infrastructure/Pipeline/`); the OpenTelemetry export to Application Insights, registered only when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set (`Infrastructure/Telemetry/`); the start-up line saying whether the Key Vault's demonstration value `Demo:VaultValue` resolved, never the value (`Infrastructure/Vault/`) |
| `src/PpaSettlement.Seed` | The seed job's console entry point, which also writes the demo month's file ("The database and the seed job" below) |
| `src/PpaSettlement.Move` | The database move's copy job, a console run with `ConnectionStrings__Source` and `ConnectionStrings__Target` in its environment: it refuses unless both databases stand at its own last migration and the target holds no row, copies every table of the model in foreign-key order inside one transaction on the target (`CopyPlan.cs`: the order read from the model, each cycle of foreign keys broken at its key that holds a nullable column, that column written empty and set in a second pass), and compares each table's row count and SHA-256 (each row's JSON hashed, the hashes joined in key order and hashed again) on both sides before and after the commit (`DatabaseMove.cs`); a retry that finds the target filled after its commit started, whose answer was lost, compares instead of refusing. Exit codes: 0 every table equal; 1 a table differs, nothing committed; 2 refused, nothing written; 3 another failure, nothing committed; 4 the copy is committed (or its commit's outcome is unknown) and its check after the commit failed or found a difference |
| `src/PpaSettlement.Web` | The page, its own Node project, apart from the .NET solution: `package.json` (every package at an exact version, `engines.node`, the scripts), `package-lock.json`, `.nvmrc` (the Node version CI uses), `.npmrc` (`engine-strict`, `save-exact`), `.editorconfig` (its two-space files, beneath the repository's), `index.html` (the `noindex` meta tag, the links to the tab icon and the title), `vite.config.ts` (the React plugin, the build's own plugin that writes the Content-Security-Policy meta tag into the built `index.html` and fails a build without a valid `VITE_API_ORIGIN`, an https origin or, for a test run on this machine, `http://127.0.0.1:<port>` or `http://localhost:<port>`, the dev server's proxy of `/t/` and `/health` to `PPA_API_ORIGIN`, which hands a request for HTML under `/t/`, a load of one of the page's own routes, to the page instead, and Vitest's `jsdom` environment), `tsconfig.json` (strict), `eslint.config.js`. `public/`, copied to `dist/`'s root by the build: `staticwebapp.config.json` (Static Web Apps' configuration: every route but the assets and `robots.txt` served `index.html`, and `noindex` and three security headers on every response), `robots.txt` (disallows everything), and the browser tab's icon (`favicon.svg`, with `favicon.ico` for browsers that take no SVG and `apple-touch-icon.png` for a phone's home screen, both drawn from it: a change to one is a change to all three). `src/`: `main.tsx`, the entry point; `App.tsx`, the router and, beside its routes, the wake-up notice; `hosting.test.ts`, the test of `public/`'s two hosting files and of the icons `index.html` names; `contentSecurityPolicy.test.ts`, the test of the build's policy plugin; `routes/`, the paths and the screen each shows (`AppRoutes.tsx`: `/`, `/features`, `/how-it-works`, `/about`, `/t/:tenant`, which goes on to `/t/:tenant/customers`, `/t/:tenant/customers/:customerId/invoices`, `/t/:tenant/customers/:customerId/correction` and `/t/:tenant/customers/:customerId/current-invoice`, which goes on to the month's issued invoice, each with its `?month=yyyy-MM`, `/t/:tenant/invoices/:invoiceId`, `/t/:tenant/runs/:runId`, and not found for any other path; `paths.ts`: what a path's parts must look like, the site's pages in the header's order, and the paths the screens link to and read; `useScrollToTop.ts`: a newly opened path starts at its top); `shell/`, every screen's frame (`Page.tsx`: Carbon's theme, light or dark by the reader's choice, kept in the browser's storage, else by the system's setting (`theme.ts`, `useDarkScheme.ts`); the header with the site's pages, the language switch (`LanguageSwitch.tsx`), the theme switch (`ThemeSwitch.tsx`) and the link into the demo (`SiteHeader.tsx`), folded into a menu on a narrow screen (`SiteMenu.tsx`); and the footer (`SiteFooter.tsx`)), the one read that wakes the sleeping database for a visit to the site's own pages (`wake.ts`) and its notice (`WakeNotice.tsx`), the breadcrumb of the demo's screens (`DemoBreadcrumb.tsx`), the product's name, the author's, the links out of the site, the language switch's labels, the units of energy, the demo's two retailers and the month the invoices open on (`constants.ts`), Carbon's DataTable strings from the page's text (`carbonText.ts`), and what the screens share: a link to another screen (`PageLink.tsx`), a part of a page as wide as the window (`Band.tsx`), and a table (`PageTable.tsx`) in a box that scrolls on its own and marks its cut edge (`ScrollBox.tsx`); `screens/`, Home, Features, How it works and About, which send no request (`HomeScreen.tsx`, `FeaturesScreen.tsx`, `HowItWorksScreen.tsx`, `AboutScreen.tsx`), About's counts of tests and rules with the release they were read at (`aboutCounts.ts`), a tenant's customers, a customer's invoices of a month (`MonthInvoicesScreen.tsx`), a month's correction beside the invoice it corrects (`CorrectionScreen.tsx`), the way to a month's current invoice (`CurrentInvoiceScreen.tsx`), an invoice as a document (`InvoiceScreen.tsx`), its status Tags (`InvoiceStatusTags.tsx`), the settlement run behind an invoice (`RunScreen.tsx`), not found, and what a screen shows while a read loads, waits, finds nothing or fails (`ReadStates.tsx`); `i18n/`, the text in English and in Japanese, one file each (`locales/en.json`, `locales/ja.json`), every key and the values its text takes (`keys.ts`), and the language a visit starts in: the reader's earlier choice, kept in the browser's storage, else the browser's language (`language.ts`); `styles.scss`, Carbon's styles compiled from Sass, and the page's own, with the frame's (`_frame.scss`), the correction screen's (`_correction.scss`), the energy colours of both themes (`_energy.scss`), the charts' (`_chart.scss`), what the site's own pages share (`_site.scss`), Home's (`_home.scss`), Features' (`_features.scss`), How it works' (`_how.scss`), About's (`_about.scss`) and the wake-up notice's (`_wake.scss`) in files of their own; `vite-env.d.ts`, typing `VITE_API_ORIGIN`; `api/`, the one way the page reads the API (`client.ts`'s `getJson`, `useApiRead.ts`'s hook, which waits out a 503 or a 429 and sends again by itself, `combinedRead.ts`'s several reads as one, `shape.ts`'s checks that an answer's body is what the page expects, `customers.ts`'s, `invoices.ts`'s and `runs.ts`'s types, and `correction.ts`'s comparison of an invoice with the one it corrects); `format/`, every figure and date as each language writes it, through `Intl` (`format.ts`: whole numbers, amounts before rounding, yen, a change in yen, unit prices, kWh from whole Wh, tax rates, dates, months, billing periods, and an instant's time in Japan; `useFormats.ts`: those of the language on screen); `demo/`, the demo month's figures (`demo-month.json`), written by the seed job's console and never by hand, the one module that reads them and works out the rest (`month.ts`), the time production's current invoice was approved, which the file leaves out (`approval.ts`), the specification's worked half-hour, shared in both ways (`workedHalfHour.ts`), a chart's three energies with its legend (`energy.tsx`), the chart of one day by half-hour (`DayChart.tsx`) and the month's grid of half-hours (`MonthGrid.tsx`); `chart/`, the parts of any chart: a mark moved by the keyboard and a pointer (`usePlotMark.ts`), bars on one scale (`BarRows.tsx`) and the table of a chart's figures (`ChartTable.tsx`); `test/`, the helpers the tests share (`page.tsx`) and the seed's two invoices (`seededPair.ts`). Each folder's Vitest tests are beside its files (`*.test.ts`, `*.test.tsx`) |
| `tests/PpaSettlement.Tests` | Tests that need no database: unit, property, anchor, model conformance |
| `tests/PpaSettlement.IntegrationTests` | Tests against SQL Server in a container (Testcontainers), which need Docker, in a folder per area (`Api/`, `Commands/`, `Data/`, `Isolation/`, `Move/`, `PinnedRuns/`, `Seed/`, `Tenancy/`), with the helpers the areas share in `Fixtures/` (the SQL Server fixture, the test database, the seeded host, the Testcontainers setup, the database activity reader and the relay), while `Commands/` keeps the command host, the month of readings, the seeded ids, the session reader and the interleavings (`CommandHost`, `MonthOfReadings`, `Seeded`, `SessionOf`, `Interleaving.cs`), the first three of which other areas use too, as `Fixtures/TestDatabase.cs` uses the command host; also two unit tests that start no container, both in `Fixtures/`: `TestcontainersSetupTests` and this project's `EveryTestHasOneKind` |
| `tests/PpaSettlement.Testing` | The class library both test projects reference, not a test project itself: the list of test kinds and the check that every test has one, which each test project's `EveryTestHasOneKind` runs on its own tests, the `SPEC.md` section 2 parser, the expected 404 body, the repository root finder, the recorder of what the telemetry exporter would send, and the database faults the wake-up tests inject (`DatabaseFault.cs`: an error at a connect or a command; `WakeUpError.cs`: the paused database's error 40613, a SQL error of any number (`SqlErrors`: the -2 timeout, 208) and a clock a test moves; `FailsWhenCancelled.cs`: an error of its own just after a try's deadline) |
| `e2e/` | The end-to-end tests, a Node project of its own: `package.json` (every package at an exact version, `engines.node`, the scripts), `package-lock.json`, `.nvmrc` and `.npmrc` as the page's, `.editorconfig`, `tsconfig.json`; `playwright.config.ts` (the two servers it starts, the API and the built page; one worker; a trace kept on a failure; the HTML report on CI); `run.ts` (what a run's parts share: the ports, the SQL Server image, the container's name, rule R5's limit); `global-setup.ts` (the database: a SQL Server container, the committed `migrations.sql`, then the seed job) and `global-teardown.ts` (removes the container, prints the run's count of data requests, and fails the run when any 60 seconds hold 30 or more); `fixtures.ts` (the `test` every spec imports, which counts the API's data requests, paces them and opens one of the site's own pages with its read, and the page's text by key and language); `tests/`: `smoke.spec.ts`, `front.spec.ts` (the site's own pages, whole while the API is blocked, and sending nothing but the read that wakes the database), `site.spec.ts` (the ways between them and into the demo), `wake.spec.ts` (that read's notice, from a 503 to ready, and that it covers nothing for good), `frame.spec.ts` (Home, the languages, the theme switch, the menu on a phone, not found, the waits and the retry), `correction.spec.ts` (tenant A's correction beside the invoice it corrects, in each language) and `views.spec.ts` (each tenant's chain through the views, at 1280 and 360 pixels wide, with their screenshots). `test-results/` and `playwright-report/`, a run's output, are ignored |
| `infra/` | The Azure hosting as Bicep at resource-group scope: `main.bicep` and its modules (`observability`: Log Analytics with one saved query, and Application Insights; `app`: the Linux plan and the web app running the image, its health check path, the Application Insights connection string, the Key Vault reference `Demo__VaultValue` and the page's origin `Cors__PageOrigin`; `page`: the page's Static Web App on the Free plan, in the region `pageLocation` sets, staging environments off, whose host name `main.bicep` outputs and builds the web app's `Cors__PageOrigin` from; `sql`: the Entra-only SQL server and the free-tier database; `alerts`: the action group to the owner's address and, on the free profile, the alert at half the database's monthly free allowance; `keyvault`: the vault in RBAC mode, its one demonstration value generated at each deploy, and the web app identity's Key Vault Secrets User role on it), and `main.bicepparam`, which sets the two regions (Japan West, and East Asia for the page) and reads every id and the alerts' address from the environment |
| `Dockerfile`, `.dockerignore` | The API's container image, in two stages: the .NET SDK image restores in locked mode and publishes `src/PpaSettlement.Api`; the ASP.NET Core runtime image holds only the published output and runs it as its non-root user on port 8080, `/health` naming the commit given as the `BUILD_COMMIT` build argument. Both base images are pinned by digest. The build context is the build's own files and `src/` alone, without the page's `src/PpaSettlement.Web/` (`.dockerignore`). `docker build -t ppa .` builds it |
| `.github/` | The CI workflow (`workflows/ci.yml`), run on every pull request into the three long-lived branches and on every push to them; the deployment (`workflows/deploy.yml`), run on every push to `main` and by hand, which pushes the image to GHCR, previews and applies `infra/`, applies the migrations, makes the app's database user, runs the seed job, has App Service resolve the app's Key Vault reference again, moves the app to the new image and smoke-tests the live URL, keeping the databases that exist and the one the app's connection setting names (the job `deploy`), then builds the page with the API's origin in a job with read access to the repository alone (`build-page`), which hands `dist/` on as an artifact of the run, and in a third job (`deploy-page`) reads the page's Static Web Apps deployment token with the deploy identity and masks it, uploads the built page and smoke-tests it; the database move (`workflows/db-move.yml`), run by hand on `main` only, in the deployment's environment and concurrency group, with an action and a target database: `move` makes the target on the free tier (refused unless its preview creates that one database and deletes none), migrates it, runs the copy job, and only when every table is equal switches the app to it and smoke-tests it; `switch` points the app at an existing database, the way back; `retire` deletes the target, refused while the app's connection setting names it; the pull request template (`pull_request_template.md`) |
| `docs/` | Documents beside the rules: `deployment.md`, the live service's Azure resources and what each costs, what its telemetry sends and never records, the saved query and App Service's health check, what the owner set up once, what a deploy runs, the database move's runbook ("Moving the database": when, the inputs and commands, what each step checks, the way back before and after retiring, the cost), and the first deploy's measurements with the commands that read them |
| `.githooks/` | The tracked git hooks: the leak scan at commit and push |
| `tools/ci/` | The scripts the workflows run, each saying at its top what it does and, all but `kind_summary.py`, which workflow runs it: the per-kind test summary CI's `test` job prints (`kind_summary.py`); the deployment's and the database move's reads of the server, the app and its databases (`read-databases.sh`, `app-database.sh`, `connection_database.py`, `database-name-rule.sh`), the app's database user (`database-user.ps1`), the what-if gate the move's previews pass (`what_if_gate.py`), the live URL's smoke test (`smoke-test.sh`) and the page's (`page-smoke-test.sh`: the page, built for the web app's origin, its `noindex`, `robots.txt` and a deep link, and the API's CORS answer to the page's origin and to another); and the scripts' unit tests (`tests/`), which CI's `test` job runs |
| `tools/git-leak-scan/` | The leak scan the hooks and CI run, and the gitleaks version it pins (`config.json`) |
| `PpaSettlement.slnx`, `global.json`, `nuget.config`, `Directory.Build.props`, `Directory.Packages.props` | The solution; the .NET SDK version and its roll-forward to a later patch; nuget.org as the only package source; the properties every project shares (the target framework, the committed lock files and locked restore in CI); every package's exact version, set once |
| `LICENSE` | The MIT licence |
| `SPEC.md`, `CONTRIBUTING.md`, `AGENTS.md` | The domain rules; how changes land; this file, the layout and every command |

### A route's request

The rule, for every route whose request type has properties: its endpoint reads route values and the query string
only, and each property names its one source.

- In the endpoint's `Configure()`:
  `RequestBinder(new RequestBinder<TRequest>(BindingSource.RouteValues | BindingSource.QueryParams))`, where `TRequest`
  is the route's request type and `BindingSource` is FastEndpoints' enum. No JSON body and no form is read.
- On the request type: a value from the path takes `[RouteParam]`, a value from the query string `[QueryParam]`.

Why both. FastEndpoints otherwise fills a property from every source that carries a value under the property's name, a
later source winning. Without an attribute, the run route's first version answered
`/t/tenant-a/runs/{an id no run has}?id={a real run}` with the real run: the query string's `id` overrode the route's.
With `[QueryParam]` alone, a JSON body filled the property, on a GET too, whenever the query string carried no value
for it. The limited binder still reads both route values and the query string, so the attribute is what keeps the
other one out: with no attribute, a route value alone filled a property meant for the query string, and where both
carried a value under its name the query string's won (both under the default binder); with `[QueryParam]` under the
limited binder, a route value alone left the property empty (measured on FastEndpoints 9.0.0; the tests below hold
the outcome).

A missing or malformed value answers the pipeline's 400. A value that does not convert to its property's type (an id
that is not a GUID) fails at binding; every other check is the request's FluentValidation validator, in the same file
as the request, which the pipeline (`src/PpaSettlement.Api/Infrastructure/Pipeline/ValidationBehavior.cs`) runs before
the handler.

The examples:
- the run route: `RunQuery` and `RunEndpoint` in `src/PpaSettlement.Api/Features/Runs/Runs.cs`, `Id` a `[RouteParam]`.
  `RunIdIsReadFromTheRouteOnly` (`tests/PpaSettlement.IntegrationTests/Api/RunsRouteTests.cs`) sends another run's id in
  the query string, then in a JSON body, and gets the path id's 404 each time;
- the customer-invoices route: `CustomerInvoicesQuery`, `CustomerInvoicesQueryValidator` and
  `CustomerInvoicesEndpoint` in `src/PpaSettlement.Api/Features/CustomerInvoices/CustomerInvoices.cs`, `Id` a `[RouteParam]` and
  `Month` a `[QueryParam]` that the validator requires as `yyyy-MM`. `CustomerInvoicesReadEachFieldFromItsSource`
  (`tests/PpaSettlement.IntegrationTests/Api/CustomerInvoicesRouteTests.cs`) gets the path id's 404 with an `id` in the
  query string, and the missing month's 400 with the month only in a JSON body.

## Commands

Requirements: the .NET SDK 10.0.405 or a later patch of the 10.0.4xx band (`global.json` rolls forward to the newest
one installed); Docker for the integration tests and the end-to-end tests.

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

### The page

Requirements: Node at the version `src/PpaSettlement.Web/.nvmrc` names, 24.24.0, which CI uses; `package.json`'s
`engines.node` accepts 24.22.0 or a later 24.x, and `.npmrc`'s `engine-strict` refuses any other. Run in
`src/PpaSettlement.Web`. Carbon's packages run IBM's telemetry at install time; every install sets
`IBM_TELEMETRY_DISABLED=true`, which turns it off:

```sh
export IBM_TELEMETRY_DISABLED=true
```

| Step | Command |
|---|---|
| Install from the lock file | `npm ci` |
| Lint | `npm run lint` |
| Check the types | `npm run typecheck` |
| Unit tests (Vitest) | `npm test` |
| Build to `dist/` | `VITE_API_ORIGIN=<the API's origin> npm run build` |
| The dev server | `npm run dev` |

`npm ci` installs exactly what `package-lock.json` holds and fails when it and `package.json` disagree. A package is
added or changed only with its pull request (`CONTRIBUTING.md`, "Third-party code"), at an exact version, and the lock
file committed with it. A built page reads the API at `VITE_API_ORIGIN`, an https origin alone,
`https://<host>[:port]` in lower case, such as `https://api.example.com`, or, for a test run against an API on this
machine, `http://127.0.0.1:<port>` or `http://localhost:<port>`. Vite writes it into the code at build time; the build
also names it in the built `index.html`'s Content-Security-Policy, and fails without it, or with a value of another
form, naming the variable; CI's build sets `https://api.example.invalid`. The dev server and the unit tests
need no value, and the dev server's page carries no Content-Security-Policy; on the dev server, unset, the page reads
its own origin. The dev server forwards `/t/` and `/health` to the origin in `PPA_API_ORIGIN`, so the page on the dev
server reads the API as its own origin and needs no CORS. A request under `/t/` that asks for HTML, as a browser's load
or reload of one of the page's own routes does, gets the page instead; the page's reads, sent with fetch's default
`Accept: */*`, go to the API.

### The end-to-end tests

Requirements: the .NET SDK above; Docker running; Node at the version `e2e/.nvmrc` names, 24.24.0, with the same
`engines.node` range as the page's; and the page's packages installed ("The page" above), since the run builds the
page. Run in `e2e`:

| Step | Command |
|---|---|
| Install from the lock file | `npm ci` |
| Install the browser, once for each Playwright version | `npx playwright install chromium` |
| Check the types | `npm run typecheck` |
| Every end-to-end test | `npm run e2e` |
| The tests whose title matches | `npm run e2e -- -g "<title>"` |

`npm run e2e` starts everything it reads, on 127.0.0.1, and stops it: the API by `dotnet run`, the page built with that
API's origin and served, and a SQL Server container with the migrations and the seed job's chain. It uses the ports
7450 (the API), 7451 (the page) and 7452 (the database); `E2E_API_PORT`, `E2E_PAGE_PORT` and `E2E_DB_PORT` set others.
The database's password is made for each run and kept in memory. Every request comes from one address, which rule R5
limits, so a test calls the fixture's `paceApi` before the page reads the API, and may wait there for its share; one
of the site's own pages reads it too, once a visit, and the fixture's `openSite` opens such a page with that read paced.
The views' screenshots are in `e2e/test-results/screenshots`, and a failed test's trace in its own folder of
`e2e/test-results`; the next run empties both.

### Tests by kind

Every .NET test carries one xUnit trait `Kind`; `<kind>` above is its value, such as `unit` or `model-conformance`.
The page's Vitest tests ("The page" above) and the end-to-end tests carry none.
`CONTRIBUTING.md`, "Testing", lists the kinds and maps each to its name in `SPEC.md` section 10. `dotnet test` runs on
VSTest here, so `--filter` takes VSTest's syntax (`Kind=unit`). The integration tests need Docker running.

### A migration

`dotnet-ef` is a local tool, at the version the repository's tool manifest (`.config/dotnet-tools.json`) pins.
`src/PpaSettlement.Migrations` is both the migrations project and the startup project: it holds the migrations, the
model snapshot and the design-time factory, `SettlementDbContextFactory`, and references `src/PpaSettlement.Data`,
where the model is. The EF tools build the context through that factory, whose server is under the reserved
`.invalid` domain, so the tools connect to no database.

```sh
dotnet tool restore
dotnet tool run dotnet-ef migrations add <Name> --project src/PpaSettlement.Migrations --startup-project src/PpaSettlement.Migrations
dotnet tool run dotnet-ef migrations script --idempotent --project src/PpaSettlement.Migrations --startup-project src/PpaSettlement.Migrations --output src/PpaSettlement.Migrations/migrations.sql
```

The second command writes again `src/PpaSettlement.Migrations/migrations.sql`, the idempotent SQL of every migration,
committed with the migration it holds so that a pull request shows the SQL the migration runs. CI's `migrations` job
writes the script from the migrations again and fails when it differs from the committed file by a byte.

A migration adds two files to the project's root, `src/PpaSettlement.Migrations/`, beside the earlier ones:
`<timestamp>_<Name>.cs` and `<timestamp>_<Name>.Designer.cs`, both in the namespace `PpaSettlement.Migrations`, so
no `--output-dir` or `--namespace` is needed. It also updates `SettlementDbContextModelSnapshot.cs` there. To take back
the last migration before it is committed, delete its two files and restore the snapshot and the SQL:

```sh
git restore -- src/PpaSettlement.Migrations/SettlementDbContextModelSnapshot.cs src/PpaSettlement.Migrations/migrations.sql
```

`dotnet tool run dotnet-ef migrations remove` is not the way back here: it cannot reach a database through the
design-time factory, so it needs `--force`, and it rewrites the snapshot in a different form.

The model must match `SPEC.md` section 2, which the `model-conformance` test checks. A change to a record table lands
in one pull request with the model and its migration; the full rule, and how any other `SPEC.md` change lands, is in
its opening paragraph.

### The database and the seed job

The seed job writes the reference data (tenants, customers, plants, contracts, sites, fixed ratios), then each
tenant's chain through the four commands (a month of readings, its settlement, invoice and approval, then one
corrected reading and the correction's run, invoice and approval), to a SQL Server 2022 database that starts empty:
step 2 creates it with no tables, and the migrations build them. On a database that already holds a tenant it writes
nothing. The migrations are applied the way CI applies them: one idempotent script, applied with `sqlcmd`. It is the
committed `src/PpaSettlement.Migrations/migrations.sql`, which CI keeps equal to the script the migrations generate.
No password goes on a command line.

Requirements: `sqlcmd`, the ODBC one from Microsoft's Command Line Utilities for SQL Server (version 16 or later; on
Linux the `mssql-tools18` package, which CI uses). It reads the password from the environment variable
`SQLCMDPASSWORD`. The seed job reads its connection string, in the form
`Server=<host>,<port>;Database=PpaSettlement;User Id=<login>;Password=<password>;TrustServerCertificate=True`, from
the environment variable `ConnectionStrings__Settlement`, the name the API reads too. Its value holds a password:
never commit it, print it or write it into a file.

`TrustServerCertificate=True` and `sqlcmd`'s `-C` turn off the check of the server's certificate: they are for a local
container's self-signed certificate only. Against any other server, such as a hosted database, leave both out, so the
connection is encrypted with the server's certificate validated (`Encrypt=True` in the connection string; `-N` for
`sqlcmd` 16, while `mssql-tools18` encrypts by default).

1. Set both variables at a prompt that hides what is typed, never as a value on a command line. In bash, `export` is
   what hands a variable to the commands the shell runs; without it, `sqlcmd` and the seed job do not see it.
   `IFS=` keeps a value's leading and trailing spaces.

   ```bash
   IFS= read -rs -p 'Password for the login: ' SQLCMDPASSWORD && echo && export SQLCMDPASSWORD
   IFS= read -rs -p 'Connection string: ' ConnectionStrings__Settlement && echo && export ConnectionStrings__Settlement
   ```

   In PowerShell (5.1 and 7), a masked prompt; `$env:` variables reach the commands the shell runs:

   ```powershell
   $env:SQLCMDPASSWORD = [System.Net.NetworkCredential]::new('', (Read-Host -AsSecureString 'Password for the login')).Password
   $env:ConnectionStrings__Settlement = [System.Net.NetworkCredential]::new('', (Read-Host -AsSecureString 'Connection string')).Password
   ```

2. Create the database and apply the committed script. `<server>` is `<host>,<port>` and `<login>` the SQL login, as
   in the connection string. `-C` trusts the server's certificate (a local container only, as above), `-b` stops on
   the first error, `-I` turns on quoted identifiers as EF's SQL needs, and `-x` leaves a `$(` in the SQL as text.

   ```bash
   sqlcmd -C -b -S <server> -U <login> -Q "CREATE DATABASE PpaSettlement"
   sqlcmd -C -b -I -x -S <server> -U <login> -d PpaSettlement < src/PpaSettlement.Migrations/migrations.sql
   ```

   The bash form hands the script to `sqlcmd` on its input: Windows' `sqlcmd` reads a `/` in an `-i` path as the start
   of an option, so the path a Git Bash shell gives breaks there. In PowerShell, the second line is:

   ```powershell
   sqlcmd -C -b -I -x -S <server> -U <login> -d PpaSettlement -i src\PpaSettlement.Migrations\migrations.sql
   ```

   The script is idempotent: applied again, it changes nothing.

3. Run the seed job, then clear both variables (after the month's file below, where you write it):

   ```bash
   dotnet run --project src/PpaSettlement.Seed
   unset SQLCMDPASSWORD ConnectionStrings__Settlement
   ```

   In PowerShell, the second line is `Remove-Item Env:SQLCMDPASSWORD, Env:ConnectionStrings__Settlement`.

   The seed job prints one line per step (the tenant, the command, and the id or count it wrote). It exits 0 when it
   wrote the data or the database already holds a tenant, 1 on a failure, and 2 when `ConnectionStrings__Settlement`
   is not set or its arguments are not those below. A command's failure names the step and its typed error, and the
   seed's lock refused names the lock and its answer; any other failure names the exception's type and a SQL error's
   number, never its message or the connection string. Each command commits on its own, so a chain that fails part way
   leaves its earlier steps written, and a later run on that database writes nothing: the way out is a new empty
   database.

**The demo month's file,** `src/PpaSettlement.Web/src/demo/demo-month.json`, holds the seeded month's figures the page
shows without asking the API. Write it again when a pinned-run test says it differs and the numbers were meant to
move. On a database step 3 has seeded, with `ConnectionStrings__Settlement` still set:

```sh
dotnet run --project src/PpaSettlement.Seed -- --month-file src/PpaSettlement.Web/src/demo/demo-month.json
```

It only reads the database, seeds nothing and replaces the file. It exits 0 when it wrote the file, 1 on a failure,
such as a database that holds no tenant, and 2 with no path or with any other argument; on 1 before the write and on 2
the file stays as it was.

### The leak scan

Commits and pushes run the leak scan through the tracked hooks. A clone arms them once. The scan needs Python 3.11 or
later as `python` or `python3` on `PATH`, without which the hooks refuse the commit or the push. It needs gitleaks on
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
