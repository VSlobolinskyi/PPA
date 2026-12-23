# SPEC: PPA settlement

The domain rules of this service, the invariants they imply, and the tests that prove them. The code implements this
document. Where the code and this document disagree, the code is wrong or this document changes: a change to
section 2's record tables lands in one pull request with the EF Core model, since rule R3's test fails a pull request
whose record tables and model differ, and with its migration, since the deployment applies the migration and the
integration tests fail when the model has changes no migration holds; any other rule change lands first, in its own
pull request, ahead of the code that implements it. The rules are built on .NET 10, ASP.NET Core, EF Core on SQL
Server, xUnit with FsCheck, and Testcontainers.

How to read a rule. Each rule has an id (E energy, M money, I invoices and approval, T tenancy, H time, R records and
routes), and then:

- **Rule:** what the system does.
- **Invariant:** what is always true because of it.
- **Prevents:** the bug the invariant rules out.
- **Test:** the test that proves it, by kind (section 10) and name.
- **Source:** a primary source by its label in section 12, or "design choice" with the analogue it follows or its
  reason.

Japanese, French and Spanish quotes are in section 12, verbatim from the documents. Every English line beside them is
the agents' reading, checked against the source, not a translation of record. "Design choice" always names its
analogue or its reason.

## 1. What this models, and what it does not

A retailer sits between a solar plant and a corporate buyer with several sites (an indirect, physical off-site PPA).
Every month it splits the plant's half-hourly output across the buyer's sites, supplies each site's shortfall itself,
prices both, adds consumption tax and issues one qualified invoice (適格請求書) per buyer. This service models that
monthly core: **energy first, then money, then the invoice and its approval**, for several retailers (tenants) in one
deployment.

It is a simplified learning model built from public sources, with synthetic data. It is not a production billing
system.

Out of scope, each because it is a dated rate table, a market feed or another party's settlement, which a real product
adds as data rather than as new logic in this core:

- the renewable energy levy, 再生可能エネルギー発電促進賦課金 (再エネ賦課金);
- wheeling and balancing charges (inside the retailer's price in this form of PPA);
- FIT and FIP premiums (paid to the generator, not on the buyer's invoice);
- prices linked to the wholesale market (JEPX), including virtual-PPA difference settlement;
- imbalance and generation plans;
- environmental certificates;
- ingestion of meter data in the grid operator's message formats, estimated or missing values;
- the upstream settlement with the generator, and the resale of surplus;
- payment, due dates and delivery of the invoice.

## 2. The records

Every record has `Id` (`Guid`), and every record but `Tenant` carries `TenantId` (`Guid`, rule T1); the tables list
the other fields, with the C# property names. Each record has one writer, named under its heading (rule R2), and its
unique keys. Column precision: Wh as `bigint`; ratios `decimal(7,6)`; unit prices in yen per kWh `decimal(9,4)`;
amounts in yen `decimal(18,0)`. Calculations in between use C# `decimal` and are not rounded until the rule says so.
A reference, a field that holds another record's `Id`, names that record together with the row's own `TenantId`, so
each record a reference names has (`TenantId`, `Id`) among its unique keys (rule T1); a contract's designated site is
named together with the contract's own `Id`, so `Site` also has (`ContractId`, `Id`).

### Tenant
Writer: the seed job. Unique: `Key`. A retailer using the service.

| Field | Type | Meaning |
|---|---|---|
| `Key` | `string` | The URL segment that selects the tenant, `tenant-a` or `tenant-b` |
| `LegalName` | `string` | The seller's name on the invoice (synthetic) |
| `RegistrationNumber` | `string` | The seller's registration number, `T` and 13 digits (synthetic, rule I7) |

### Customer
Writer: the seed job. Unique: (`TenantId`, `Code`); (`TenantId`, `Id`). The corporate buyer.

| Field | Type | Meaning |
|---|---|---|
| `Code` | `string` | Stable code |
| `Name` | `string` | The buyer's name on the invoice (synthetic) |

### Plant
Writer: the seed job. Unique: (`TenantId`, `Code`); (`TenantId`, `Id`). The generating plant whose output the
contract sells.

| Field | Type | Meaning |
|---|---|---|
| `Code` | `string` | Stable code |

### Contract
Writer: the seed job. Unique: `CustomerId`; (`TenantId`, `Id`). One per customer: one plant, the customer's sites,
the prices and the allocation configuration.

| Field | Type | Meaning |
|---|---|---|
| `CustomerId` | `Guid` | |
| `PlantId` | `Guid` | |
| `PpaUnitPriceYenPerKwh` | `decimal` | Tax-exclusive price of the PPA share (rule M1) |
| `TopUpUnitPriceYenPerKwh` | `decimal` | Tax-exclusive flat price of top-up supply (rule E7) |
| `TaxRatePercent` | `int` | The consumption tax rate of both lines, 10 in all seed data |
| `RemainderMode` | `RemainderMode` | `LargestRemainder` or `DesignatedSite` (rule E4) |
| `RemainderSiteId` | `Guid?` | The designated site, one of this contract's own sites; set exactly when the mode is `DesignatedSite` |

### Site
Writer: the seed job. Unique: (`ContractId`, `Code`); (`TenantId`, `Id`); (`ContractId`, `Id`), which a contract's
designated site names. A supply point of the customer, covered by the contract.

| Field | Type | Meaning |
|---|---|---|
| `ContractId` | `Guid` | |
| `Code` | `string` | Stable code; orders ties (rule E4) |
| `Name` | `string` | |

### FixedRatio
Writer: the seed job. Unique: (`SiteId`, `BillingMonth`). A site's fixed share of the plant's output for one billing
month (rule E3).

| Field | Type | Meaning |
|---|---|---|
| `SiteId` | `Guid` | |
| `BillingMonth` | `DateOnly` | First day of the JST month (rule H2) |
| `Ratio` | `decimal` | Between 0 and 1 inclusive |

### GenerationReading
Writer: the reading command. Unique: (`PlantId`, `IntervalStartUtc`, `Version`). The plant's output in one half-hour.
Never updated: a corrected value is a new row with the next `Version`, and the highest version is the one in force.

| Field | Type | Meaning |
|---|---|---|
| `PlantId` | `Guid` | |
| `IntervalStartUtc` | `DateTime` | Start of the half-hour, UTC (rule H1) |
| `Version` | `int` | 1 for the first value, one more per correction |
| `EnergyWh` | `long` | Whole Wh, 0 or more |

### ConsumptionReading
Writer: the reading command. Unique: (`SiteId`, `IntervalStartUtc`, `Version`). A site's consumption in one
half-hour; versions as for `GenerationReading`.

| Field | Type | Meaning |
|---|---|---|
| `SiteId` | `Guid` | |
| `IntervalStartUtc` | `DateTime` | Start of the half-hour, UTC |
| `Version` | `int` | |
| `EnergyWh` | `long` | Whole Wh, 0 or more |

### SettlementRun
Writer: the settlement command. Unique: (`TenantId`, `Id`) (several runs per month by design). One computation of one
customer's month, from the readings in force when it ran. Never updated; a new run is a new row.

| Field | Type | Meaning |
|---|---|---|
| `CustomerId` | `Guid` | |
| `BillingMonth` | `DateOnly` | First day of the JST month |
| `CreatedAtUtc` | `DateTime` | |
| `GenerationWh` | `long` | The month's generation, the sum of its intervals |
| `SurplusWh` | `long` | The month's surplus, the sum of its intervals (rule E6) |

### SettlementInterval
Writer: the settlement command. Unique: (`SettlementRunId`, `IntervalStartUtc`). The run's copy of one half-hour's
generation and its surplus, so a run can be checked after readings change.

| Field | Type | Meaning |
|---|---|---|
| `SettlementRunId` | `Guid` | |
| `IntervalStartUtc` | `DateTime` | |
| `GenerationWh` | `long` | Copied from the reading |
| `SurplusWh` | `long` | Generation not allocated to any site |

### Allocation
Writer: the settlement command. Unique: (`SettlementRunId`, `SiteId`, `IntervalStartUtc`). One site's share of one
half-hour.

| Field | Type | Meaning |
|---|---|---|
| `SettlementRunId` | `Guid` | |
| `SiteId` | `Guid` | |
| `IntervalStartUtc` | `DateTime` | |
| `ConsumptionWh` | `long` | Copied from the reading |
| `PpaWh` | `long` | The site's PPA share |
| `TopUpWh` | `long` | `ConsumptionWh - PpaWh` |

### Invoice
Writer: the invoicing command. Unique: (`TenantId`, `Number`); (`TenantId`, `Id`); `CorrectsInvoiceId`, where it is
set (rule I5). Written once; while it has no approval, the same command may delete it to rebuild it (rule I4). Its status is derived, never stored: **draft** without an `Approval`, **issued**
with one, **superseded** when another issued invoice corrects it.

| Field | Type | Meaning |
|---|---|---|
| `CustomerId` | `Guid` | |
| `SettlementRunId` | `Guid` | The run it prices |
| `BillingMonth` | `DateOnly` | The period it covers |
| `Number` | `string` | `<tenant key>-<yyyyMM>-<customer code>-<n>`: n is 1 for the month's first invoice, one more per correction; a rebuilt draft keeps its n |
| `CorrectsInvoiceId` | `Guid?` | The issued invoice this one corrects (rule I5) |
| `CreatedAtUtc` | `DateTime` | |
| `TotalYen` | `decimal` | Taxable amounts plus tax, over all rates (rule M3) |

### InvoiceLine
Writer: the invoicing command, with its invoice. Unique: (`InvoiceId`, `SiteId`, `Kind`).

| Field | Type | Meaning |
|---|---|---|
| `InvoiceId` | `Guid` | |
| `SiteId` | `Guid` | |
| `Kind` | `LineKind` | `Ppa` or `TopUp` |
| `Description` | `string` | What was supplied, for example "Electricity, PPA share, site S01, 2026-11" |
| `EnergyWh` | `long` | The site's month total of that kind |
| `UnitPriceYenPerKwh` | `decimal` | Copied from the contract |
| `TaxRatePercent` | `int` | |
| `AmountYen` | `decimal` | Whole yen, tax-exclusive (rule M1) |

### InvoiceTaxLine
Writer: the invoicing command, with its invoice. Unique: (`InvoiceId`, `TaxRatePercent`).

| Field | Type | Meaning |
|---|---|---|
| `InvoiceId` | `Guid` | |
| `TaxRatePercent` | `int` | |
| `TaxableAmountYen` | `decimal` | Sum of the lines at this rate |
| `TaxYen` | `decimal` | Rule M2 |

### Approval
Writer: the approval command. Unique: `InvoiceId`. Never updated or deleted.

| Field | Type | Meaning |
|---|---|---|
| `InvoiceId` | `Guid` | |
| `ApprovedBy` | `string` | The approver's name, as given to the command (synthetic) |
| `ApprovedAtUtc` | `DateTime` | The issue date on the invoice is this instant's JST date |

### Commands, the seed job and the routes

The reference data (tenants, customers, plants, contracts, sites, fixed ratios) is written only by the seed job or a
scenario. Every other record is written through one of four commands. Each takes the tenant first, runs in one
database transaction, and either succeeds with the result named below or fails with a typed error (a code such as
`NotFound`, `MissingReadings`, `InvalidRatios`, `StaleRun`, `AlreadyApproved`, `MissingItems` or `InvalidInput`, and a
message naming the cause) and writes nothing. A command whose write loses a unique key to another command's write
committed meanwhile (two reading commands taking one `Version`) fails with `ConcurrentWrite`, naming the record, and
writes nothing; sent again, it runs on what the other wrote (a reading command writes its values at the next `Version`
above the other's). A command chosen as the victim of a deadlock with another command's write is run again from the
start, in a new transaction, where the program running it retries the database's transient errors (the seed job does,
for about two minutes in all); where it is not run again (a program that does not retry, or its retries spent) it
fails with `ConcurrentWrite` and writes nothing, never with the database's own error. An approval and an invoicing
command that rebuilds the same draft, sent at once, meet at the approval's reference to that draft: the one whose
write comes second fails with `ConcurrentWrite`, naming the invoice, and writes nothing, and where the two deadlock
instead, the victim is run again or fails as the sentence before says. Sent again, an approval whose draft was rebuilt
finds no such invoice (`NotFound`), and an invoicing command whose draft was approved corrects the issued invoice
(rule I5).

| Command | Input | Writes | Returns |
|---|---|---|---|
| Reading | plant or site, half-hour start, Wh, for many half-hours | a reading per value, at the next `Version`; a command that names one half-hour of one plant or site more than once is refused as invalid input and writes nothing | the count written |
| Settlement | customer, billing month | one `SettlementRun` with its intervals and allocations, read from one consistent view of the month's fixed ratios and readings: a reading command that commits while the run reads is seen whole or not at all | the run's id |
| Invoicing | a settlement run, which must be the customer's latest for the month (else `StaleRun`) | a draft `Invoice` with its lines and tax lines, correcting the month's current invoice if there is one (rule I5); deletes the month's earlier draft, if any | the invoice's id |
| Approval | the approver's name, 1 to 200 characters and not only white space (else `InvalidInput`); an invoice of the tenant (else `NotFound`), still a draft (else `AlreadyApproved`), whose run is its customer's month's latest when the approval reads it (else `StaleRun`), with none of rule I2's items empty (else `MissingItems`) | one `Approval` | the approval's id |

- **The seed job** is a console entry point. It runs once against an empty database, at deployment and at the start
  of each integration test fixture. It writes the reference data (tenants, customers, plants, contracts, sites, fixed
  ratios) directly, then runs the four commands: a month of readings for each tenant, its settlement, invoice and
  approval, then one corrected reading and the correction's run, invoice and approval (rule I5). On a database that
  already holds a tenant it stops without writing. Given a file's path, it seeds nothing: it reads a seeded database
  and writes the demo month's file, the figures of that month the page shows without asking the API.
- **The public deployment** is the service running on its public URL. It exposes these read routes only, all `GET`:
  the data routes `/t/{key}/customers`; `/t/{key}/customers/{id}/invoices?month=yyyy-MM`; `/t/{key}/invoices/{id}`
  (the items of rule I2: seller name and registration number, period, buyer name, and the issue date once issued; with
  the lines, tax lines, approval and correction chain); `/t/{key}/runs/{id}` (month totals per site and the surplus);
  and `/health` and `/robots.txt`. A missing record is 404 with a problem-details body. Only the data routes read the
  database. The page, the service's reader in a browser, is a separate site on Static Web Apps, at its own host, so
  its reads of the data routes cross origins. What `/health` and `/robots.txt` answer, the header on every response,
  and a data route's answer while the database is paused are rule R4's; how many data requests one client address may
  send, and the answer past that, are rule R5's; which origin may read the data routes from a browser is rule R6's.
- **A scenario** is a test's loader: it writes reference data and runs the commands under a given tenant, through the
  same code as the seed job but without its empty-database check. Customer and plant codes are unique per tenant, so
  a loader prefixes every code it writes with the scenario's name, which no seeded code uses.

**R1. Commands, not public writes.**
- Rule: the public deployment exposes the read routes above only. The commands are run by the seed job and the tests.
- Invariant: no HTTP route writes.
- Prevents: an anonymous visitor approving or rewriting an invoice on the live URL.
- Test: integration `PublicRoutesAreReadOnly`.
- Source: design choice, because the live URL has no sign-in (section 11), so a write route would let anyone issue an
  invoice.

**R2. One writer per record.**
- Rule: each record is inserted, updated or deleted only by the writer named under its heading in this section.
- Invariant: running a command changes only the records it is the writer of.
- Prevents: two code paths writing one record, so neither can be trusted to keep its rules.
- Test: integration `CommandsWriteOnlyTheirRecords` (runs each command and compares every other table before and
  after).
- Source: design choice, because each rule above is enforced in one place only, the record's writer.

**R3. This section is the model.**
- Rule: the EF Core model has exactly the records of this section, with these property names and types, and the
  precision and unique keys stated. Only scalar properties are compared; navigation properties are allowed and not
  compared.
- Invariant: as stated.
- Prevents: a field that the code has and the rules never mention, or the reverse.
- Test: model conformance `SpecRecordsMatchModel` (parses this section's tables and compares them with the model).
- Source: design choice, because the rules refer to fields by name, so the names must exist.

**R4. Only the data routes reach the database.**
- Rule: on the public deployment, only the data routes under `/t/{key}/` read the database; the rest is answered from
  the host alone.
  - `GET /health` answers 200 with a short body naming its status while the process runs, and reads no database or
    other service.
  - `GET /robots.txt` answers `text/plain` with `User-agent: *` and `Disallow: /`, and reads no database.
  - Every response carries the header `X-Robots-Tag: noindex`, problem responses and the framework's own 404, 405 and
    500 answers included.
  - A data route's database work takes at most 20 seconds in all, its attempts and the waits between them included.
    Each attempt's connect is cut to the time left of the 20 seconds or to 8 seconds, whichever is less, and its
    command to the time left, so the bound holds (SqlClient's default connect timeout alone is 15 seconds) and a
    connect the database holds without answering ends in time for a fresh attempt. The route retries within the 20
    seconds on the SQL Server errors EF Core counts as transient, the database's wake-up error among them (error
    40613, "Database ... is not currently available", which a paused database returns while it resumes), and on a
    connect the 8 seconds end before the connection opens, the same retries for all. The database takes about a
    minute to wake, so a request does not wait it out; the caller retries. When the retries run out, it answers 503
    with a problem-details body (RFC 9457) and the header `Retry-After: 30`, never 500; the body holds no exception
    message, stack trace or server name. A command still running when the 20 seconds end is cut, and the request
    answers the same 503.
  - When the free tier's monthly allowance is spent, the database stays paused until the allowance resets at the start
    of the next calendar month, and the data routes answer the same 503. The service cannot tell a waking database
    from a spent one, so the 503's body always says both: the database is waking, which takes about a minute, and if
    its monthly allowance is spent it stays paused until the start of the next calendar month. So `Retry-After` is not
    read as a promise.
- Invariant: no request outside `/t/{key}/` opens a database connection; every response carries
  `X-Robots-Tag: noindex`; a paused database is never answered with 500.
- Prevents: a health probe waking the database; crawlers spending the database's allowance; a page a crawler fetches
  entering a search index; a visitor after idle meeting a server error, or an error body that shows the code's
  internals.
- Test: unit `HealthNeverTouchesTheDatabase`, `PausedDatabaseAnswers503` (the wake-up error injected and the clock
  controlled, because a SQL Server container never returns that error), `CappedConnectIsRetriedWithinTheBudget` (a
  server that accepts a connect and never answers, under a test policy whose limits are a few seconds in place of the
  20 and the 8, on the real clock, since SqlClient's connect timeout runs on it: the connect ends at its limit and is
  tried again, and the work fails as the retries run out, which a data route answers 503, never 500); integration
  `RobotsTxtAndUnknownPathReadNoDatabase` (`/robots.txt`, and `GET /anything` answering 404, each with no database
  connection), `EveryResponseIsNoindex`, `LaterAttemptGetsAFreshConnect` (the first connect held without an answer,
  a later one answered by the test database: the data route answers 200 within the 20 seconds).
- Source: design choice, because the database is a free tier that pauses after idle and has a monthly allowance, and
  the live URL is for people, who reach it from a link, not for crawlers. `robots.txt` keeps compliant crawlers off
  every path, so they spend nothing of the allowance; `noindex` keeps any page a crawler does fetch out of a search
  index. Neither stops a crawler that ignores them, and a disallowed URL can still be listed from a link elsewhere.
  The retries and the 503 turn the database's wake-up minute into an answer the caller can act on. The connect's 8
  seconds: two attempts and the first wait between them, 1 second, fit in the 20 (8 + 1 + 8 = 17), and the four
  data requests answered 200 in `docs/deployment.md`'s table ("The database"), 2026-12-16 to 2026-12-19, took 2.14 to
  3.37 seconds in all, the network included, so a connect not open in 8 seconds is held, not slow.

**R5. Each client address is limited on the data routes.**
- Rule: on the public deployment, the data routes admit at most 30 requests (permits) from one client address in each
  fixed window of 60 seconds, counted per address, and queue none. Every request to a data route counts, whatever it
  answers. The limit is decided before the tenant's key is looked up or anything reads the database. Past it, until
  the window ends, a data route answers 429 with a problem-details body and `Retry-After: 60`, the window's length and
  the most a caller waits; rule R4's `X-Robots-Tag` is on it, as on every response. `/health` and `/robots.txt` are
  not limited and do not count.
  - App Service's front ends are the load balancers that terminate TLS before the app [APPSVC-CONTAINER],
    [APPSVC-NET]; a peer on their networks is one in the private ranges `10.0.0.0/8`, `172.16.0.0/12` and
    `192.168.0.0/16`, which App Service's page gives for trusting its load balancer [APPSVC-NET]. When the
    connection comes from such a peer, a request's client address is the rightmost `X-Forwarded-For` entry, its port,
    if it has one, dropped [ASPNET-PROXY]; an entry to its left, which a client can write, never chooses the address
    a request is counted under. A request from such a peer whose rightmost entry is missing or not an address is
    counted under the connection's own address, as is a request from any other peer; requests with no address at all
    share one count, limited like any other.
- Invariant: no client address is admitted more than 30 data-route requests in one window; a 429 opens no database
  connection; `/health` and `/robots.txt` never answer 429.
- Prevents: one anonymous caller spending the database's monthly allowance with a burst of repeated reads, and a
  caller escaping its limit by writing its own `X-Forwarded-For`. Outside the bound:
  - a caller under the limit still spends the allowance, up to 43,200 data requests a day from one address;
  - many addresses each have their own 30;
  - one data request every quarter of an hour keeps the free database from pausing, which no per-address limit stops:
    free databases "automatically pause after 15 minutes of inactivity" (Microsoft's page, quoted in
    `docs/deployment.md`, "The database", where the pauses measured on 2026-12-16 came about 20 and 22 minutes
    after the last request). The vCore-seconds one data request spends are not measured;
  - the counts live in the memory of the one instance, so a restart clears them: F1 runs one, since "**Free** and
    **Shared** sites don't support scale out" (`docs/deployment.md`, "App Service's health check");
  - a browser's CORS preflight (`OPTIONS`) is not a request the rule counts: the data routes are all `GET`, and the
    CORS middleware answers a preflight before the limit, reading no database;
  - whatever these spend of the month's allowance, what follows is the owner's e-mail at half of it
    (`docs/deployment.md`, the alert's row of the resources table) and, once it is spent, rule R4's 503.
- Test: integration `DataRoutesAnswer429PastTheLimit` (on each data route: the status, `Retry-After`, `X-Robots-Tag`
  and the problem-details body), `EachClientIpHasItsOwnLimit`,
  `ClientWrittenForwardedForDoesNotChooseThePartition`, `HealthIsNotRateLimited` (`/health` and `/robots.txt`).
- Source: design choice, because the live URL has no sign-in (section 11) and the database is a free tier with a
  monthly allowance (rule R4), with ASP.NET Core's built-in rate limiter. The count is per address, not per tenant
  key, which is public in the URL, so a caller could walk through the keys. The numbers fit the service's own
  callers, each read one request: the deployment's smoke test of the live URL sends 4 data requests, none sent
  again, the page's smoke test 2, or 4 if both answer 503 at first, a release's read of both tenants' chains at most
  20, a visit that opens on one of the page's front pages 1, to wake the database, sent again only 30 seconds after a
  503 and at most 7 in all for one page load, and a person following the routes a few a minute. A lower limit would
  make that release read wait out a window; a higher one serves no reader better and lets one address spend more.
  Callers behind one shared address, such as an
  office network or a mobile carrier, share its 30: a known cost. No queue, because a queued request still reads the
  database later, so a queue delays the spend without bounding it, and holds requests in the one small
  instance. A fixed window's cost is that one address can send up to 60 within seconds across the end of one window
  and the start of the next. The built-in limiter's refusal carries the window's
  whole length as its retry time [RUNTIME-FW], so `Retry-After` is 60. On the header: the trusted ranges are App
  Service's [APPSVC-NET], though ASP.NET Core's page has no fixed range for App Service and says not to guess
  [ASPNET-PROXY]. The forwarded headers middleware reads the header from right to left, the rightmost entry first
  [ASPNET-PROXY]. That the rightmost entry is the caller's address rests on the front end setting `X-Forwarded-For` or
  appending to it, which Microsoft's pages do not state [APPSVC-CONTAINER], [APPSVC-NET]. Measured on the live app,
  2026-12-19: 31 GETs within 10 seconds to `/t/tenant-a/customers` from one address, each with a different
  client-written `X-Forwarded-For` entry (`203.0.113.1` to `203.0.113.31`); requests 1 to 30 answered 200, the 31st
  429 with `Retry-After: 60`, so a client-written entry does not choose the count. A known limit: this reading does
  not show whether the front end's peer falls inside the three ranges above. If it does not, every caller sent
  through the same front end shares one count, so one caller's 30 in a window answer the others 429 until the window
  ends; the reading looks the same either way, since one address's 31st request is refused in both cases.

**R6. Only the page's origin reads the data routes across origins.**
- Rule: on the public deployment, the data routes allow a cross-origin read from one origin alone, the page's:
  `https://<the page's host>`, set at deploy from the Static Web Apps resource, with no trailing slash, and never a
  wildcard. `Access-Control-Allow-Origin` names that origin and no other. Where no origin is set, no origin is
  allowed.
  - The method allowed is `GET`.
  - `Retry-After` is exposed, so the page reads the wait on a 429 (rule R5) and a 503 (rule R4).
  - The CORS headers are on every answer of the data routes to the page's origin, whatever its status, 200, 404, 429
    and 503 among them.
  - A request from any other origin gets no `Access-Control-Allow-Origin` header. A request with no `Origin` header
    gets the same answer it gets without this rule.
- Invariant: no answer allows an origin other than the configured one; with none configured, no answer allows any.
- Prevents: another site's script reading the API's answers through its visitors' browsers, and a page that cannot
  read the wait on a 429 or a 503. Outside the bound:
  - CORS is enforced by the browser, not by the service: "The server executes the request and returns the response,
    it's the client that returns an error and blocks the response" [ASPNET-CORS]. A request from a disallowed origin
    is still answered and still reads the database; rule R5's per-address limit is what bounds that cost;
  - a caller outside a browser is not held by CORS at all, and reads every answer as it does without this rule; the
    routes are public, with no sign-in (section 11).
- Test: integration `PageOriginIsAllowedOnEveryDataAnswer` (from the page's origin, on each data route's 200, 404, 429
  and 503: `Access-Control-Allow-Origin` naming that origin, and `Retry-After` exposed),
  `OtherOriginGetsNoCorsHeaders` (another origin, a near miss of the page's: its host under a longer name, which a
  match by prefix would allow, or on `http://`, which a match that ignores the scheme would allow; and a request with
  no `Origin` header: no CORS header on the answer; and with no origin configured, a request from the page's origin
  gets no CORS header either).
- Source: design choice, because the page is served from its own host (this section, the public deployment), so the
  browser's same-origin policy keeps its script from reading the API's answers unless the API names the page's
  origin, with ASP.NET Core's CORS middleware [ASPNET-CORS]. One origin and never a wildcard, because any site that
  could read the answers could build on the API in its visitors' browsers; none when none is set, so a deployment
  without the page's host allows no one. The origin is written without a trailing slash, since one with it matches
  no request [ASPNET-CORS]. `Retry-After` is named because it is not among the response headers available by
  default, which the Learn page lists as `Cache-Control`, `Content-Language`, `Content-Type`, `Expires`,
  `Last-Modified` and `Pragma` [ASPNET-CORS]. The CORS middleware runs after routing, as [ASPNET-CORS] requires,
  and before the per-address limit (rule R5) and the tenant's key being looked up: each of those answers a request
  without running the steps after it, so the CORS step comes first and every answer they write, the 429 and the 404
  among them, carries the headers.

## 3. Time

**H1. Half-hours in JST, stored in UTC.**
- Rule: energy is metered and settled per half-hour. A half-hour is identified by its start instant, stored in UTC and
  aligned to minute 0 or 30. Japan Standard Time is UTC+9 all year, with no daylight saving, so every JST day has
  exactly 48 half-hours.
- Invariant: every `IntervalStartUtc` is a UTC instant whose minutes are 0 or 30 and whose seconds are 0.
- Prevents: a reading shifted by nine hours into the wrong day or month; a local-time value read as UTC.
- Test: property `IntervalsAlignToHalfHours`; integration `IntervalsRoundTripAsUtc` (written and read back on SQL
  Server unchanged).
- Source: half-hourly metering and monthly sums of half-hourly values [SB-4.3], [SB-20].

**H2. A billing month is a JST calendar month.**
- Rule: billing month M runs from 00:00 JST on day 1 of M to 00:00 JST on day 1 of the next month. November 2026
  starts at `2026-10-31T15:00:00Z`; its last half-hour starts at `2026-11-30T14:30:00Z`; it has 30 × 48 = 1,440
  half-hours.
- Invariant: a month's half-hours number 48 × its days, and every reading belongs to exactly one month.
- Prevents: the first nine hours of a month billed in the previous month.
- Test: unit `NovemberHas1440HalfHours`, `MonthBoundaryIsUtc15`; property `EachIntervalInOneMonth`.
- Source: design choice, following the retail terms, which sum the half-hourly values over the billing period
  [SB-20].

**H3. A run needs complete data.**
- Rule: a run for a customer and month requires the plant's reading and every site's reading for every half-hour of
  the month. Otherwise it fails, names the missing half-hours, and writes nothing.
- Invariant: every run has one `SettlementInterval` per half-hour of the month, and one `Allocation` per site per
  half-hour.
- Prevents: a month settled on partial data that looks complete.
- Test: integration `RunWithMissingReadingWritesNothing`.
- Source: design choice, because the model has no rule for estimating a missing value; real data carries estimates
  and missing values (section 11).

## 4. Energy rules

All energy is whole Wh in `long`. One pipeline serves every contract, each half-hour, in three steps:
**entitle, integerise, cap.** For a half-hour, let G be the plant's output and C_i each site's consumption, all
whole Wh.

1. **Entitle.** Each site gets an exact rational entitlement e_i (rule E2 or E3).
2. **Integerise.** The entitlements become whole Wh a'_i whose sum is exactly the sum of the e_i (rule E4).
3. **Cap.** Each site receives a_i = min(a'_i, C_i). Surplus S = G − Σ a_i. Top-up t_i = C_i − a_i (rules E5-E7).

Why one argument covers the proportional case. With proportional entitlements, if G < ΣC then e_i < C_i for every
site with consumption, and since C_i is whole, rounding e_i up still gives at most C_i: the cap never binds, and no
energy goes to surplus while a site is short (with largest remainder; rule E5). If G ≥ ΣC then e_i ≥ C_i, rounding
down still gives at least C_i, and the cap gives each site exactly its consumption, with S = G − ΣC.

**E1. Energy is conserved every half-hour.**
- Rule: steps 1-3 above.
- Invariant: for each half-hour, Σ a_i + S = G, with every a_i, t_i and S a whole number of Wh, 0 or more.
- Prevents: allocation that loses or creates energy when it rounds each site's share separately.
- Test: property `EnergyConservedPerHalfHour`; property `AllQuantitiesWholeAndNonNegative`.
- Source: design choice, because the grid settlement body treats energy "lost in the rounding" as a settlement error
  [ELX]; the model conserves at the finest unit it carries, whole Wh, finer than the whole kWh of high-voltage billing
  [SB-4.3].

**E2. Proportional to consumption, per half-hour.**
- Rule: in a month without fixed ratios, e_i = G × C_i / ΣC. If ΣC = 0, every e_i is 0 and all of G is surplus.
- Invariant: before the cap, with `LargestRemainder`, |a'_i − e_i| < 1 for every site.
- Prevents: a ratio computed from monthly totals, which gives a site energy in half-hours it consumed nothing.
- Test: property `ProportionalShareWithinOneWh`; property `NoConsumptionNoShare` (C_i = 0 gives a_i = 0).
- Source: design choice, following the French collective self-consumption default: proportional to consumption, at
  each metering interval, up to what each consumer used [EN-5.1.2]. Japanese metering and billing are half-hourly
  [SB-4.3], [SB-20]; no public Japanese source describes a multi-site PPA split.

**E3. Fixed ratios per site and month.**
- Rule: a contract may give its sites fixed ratios for a month. Then every site of the contract has one for that
  month, the ratios sum to exactly 1, and e_i = G × r_i, replacing the proportional share. A month either has fixed
  ratios for all sites or for none; the settlement command refuses anything else and writes nothing.
- Invariant: in a fixed-ratio month, a'_i depends only on G, the ratios, the remainder mode, the designated site and
  the site codes, never on any site's consumption.
- Prevents: a site's share moving with its neighbours' demand when the customer agreed a fixed split; ratios that
  silently give away or invent energy (a sum other than 1).
- Test: property `FixedShareIgnoresOtherConsumption`; unit `RatiosNotSummingToOneRefused`,
  `PartialFixedRatiosRefused`.
- Source: design choice, following static coefficients that the organiser sets itself in the French scheme [EN-4.1],
  and Spain's coefficients, one value per consumer, summing to one for every hour of the billing period [BOE].

**E4. Integerising, by the contract's remainder mode.**
- Rule: let f_i = floor(e_i).
  - `LargestRemainder`: each site gets f_i; the k leftover Wh, k = Σ e_i − Σ f_i, go one each to the k sites with the
    largest fractional parts e_i − f_i; ties go to the lower `Site.Code` (ordinal order). In a proportional month the
    fractional parts are compared as exact integers, (G × C_i) mod ΣC, never as rounded decimals.
  - `DesignatedSite`: every site but the designated one gets f_i; the designated site gets Σ e_i minus their sum.
- Invariant: Σ a'_i = Σ e_i exactly; under `LargestRemainder` every a'_i is f_i or f_i + 1; under `DesignatedSite`
  every other site gets exactly f_i.
- Prevents: a sum off by a few Wh from per-site rounding; results that change with the order sites are loaded in.
- Test: property `IntegeriseSumsExactly`; property `LargestRemainderWithinOne`; property
  `DesignatedSiteTakesWholeRemainder`; property `ResultIndependentOfSiteOrder`.
- Source: design choice. Largest remainder is the standard apportionment method that keeps a total exact while
  moving no share by a whole unit or more; the designated site follows the grid operator's split of one supply point
  between two suppliers, where one takes a stated quantity and the other the metered value minus it [KTD-31].

**E5. No site receives more than it consumed.**
- Rule: the cap of step 3.
- Invariant: 0 ≤ a_i ≤ C_i, for every site and half-hour. In a proportional month with `LargestRemainder`, G ≤ ΣC
  implies S = 0.
- Prevents: a site invoiced for PPA energy it never used.
- Test: property `ShareCappedAtConsumption`; property `NoSurplusWhileSitesShort`.
- Source: design choice, following the French rule: the production allocated to a consumer in each metering interval
  may not exceed what was metered [EN-5.2.1].

**E6. Surplus is recorded on the run, not invoiced.**
- Rule: S is stored per half-hour on `SettlementInterval` and summed on `SettlementRun`. Under fixed ratios, what a
  site receives above its consumption goes straight to surplus, never to another site that is still short.
- Invariant: `SettlementRun.SurplusWh` = Σ `SettlementInterval.SurplusWh`; no invoice line carries surplus energy.
- Prevents: surplus billed to the buyer; surplus vanishing from the record; a fixed-ratio site's excess quietly
  topping up another site at the PPA price.
- Test: property `SurplusRecordedNotInvoiced`; property `FixedRatioExcessGoesToSurplus`.
- Source: the surplus is the retailer's to sell elsewhere [JPEA-15], [REI-25]; a consumer's excess over consumption
  becomes the operation's surplus in the French rule in force [EN-11.7].

**E7. Top-up is consumption minus the PPA share.**
- Rule: t_i = C_i − a_i, per half-hour, supplied by the same retailer, invoiced as its own line per site (rule M1) at
  the contract's flat `TopUpUnitPriceYenPerKwh`.
- Invariant: for each site and month, Σ PPA Wh + Σ top-up Wh = Σ consumption Wh.
- Prevents: a site's consumption billed twice, or a part of it never billed.
- Test: property `PpaPlusTopUpEqualsConsumption`.
- Source: the same retailer supplies the shortfall [JPEA-14]; the shortfall may be priced separately from the PPA
  share [REI-10]; the French complement is consumption minus allocation [EN-5.2.1].

## 5. Money rules

All money is `decimal`; no floating-point type holds a price, an amount or a tax.

**M1. Each line is priced once, and rounded down to whole yen.**
- Rule: each site has two lines per invoice, `Ppa` and `TopUp`, emitted even when their energy is 0. A line's amount
  is floor(EnergyWh × UnitPriceYenPerKwh / 1000), where EnergyWh is the site's month total of that kind. Unit prices
  are tax-exclusive. Nothing is rounded before this step: no per-half-hour yen, no kWh rounding.
- Invariant: `AmountYen` is a whole number and 0 ≤ exact − `AmountYen` < 1, exact being the unrounded value above.
- Prevents: yen rounded at several points so totals drift; a price applied to rounded energy.
- Test: property `LineAmountIsFloorOfExact`; anchor `AnchorInvoice` (section 9.3).
- Source: retail terms truncate each calculated total amount to whole yen [SB-4.5], and where tax is added on top,
  the taxable amount and the tax each [LP-4.4]; applying that truncation to each invoice line is this project's
  design choice, because each line is a calculated total. The month's energy is the sum of its half-hourly values
  [SB-20]. Tax-exclusive prices are a design choice following [LP-4.4]; other terms state their unit prices include
  tax [SB-3.15].

**M2. Tax once per invoice per rate, rounded down.**
- Rule: for each rate on an invoice, `TaxableAmountYen` is the sum of the line amounts at that rate, and `TaxYen` =
  floor(`TaxableAmountYen` × rate / 100). Tax is never computed per line or per site and summed.
- Invariant: one `InvoiceTaxLine` per rate present on the invoice, with the values above.
- Prevents: tax computed per line, which the tax authority does not accept as the invoice's tax, and which can fall
  short of the correct figure by up to one yen less than the number of lines (section 9.3 shows a case).
- Test: property `TaxOncePerRate`; anchor `AnchorInvoice`.
- Source: rounding once per invoice per rate, never per item [NTA-57]; several contracts billed together with the tax
  on the total [NTA-66]. The direction of rounding is free [NTA-57]; down follows the retail terms [LP-4.4].

**M3. The invoice total.**
- Rule: `TotalYen` = Σ `TaxableAmountYen` + Σ `TaxYen` over the invoice's rates.
- Invariant: as stated, and equal to Σ `AmountYen` over the lines plus Σ `TaxYen`.
- Prevents: a total that disagrees with its own lines.
- Test: property `TotalEqualsLinesPlusTax`.
- Source: design choice, because a buyer checks the total against the lines and tax lines it is printed with.

## 6. Invoices and approval

**I1. One invoice per customer per month.**
- Rule: an invoice covers one customer's month, with the lines of rule M1 for every site of the contract. At any
  time a customer's month has at most one draft. Its issued invoices form one chain: the first issue, then each
  correction pointing to the one it corrects. The current invoice is the last issued one in the chain.
- Invariant: per customer and month, at most one draft, and at most one issued invoice that no other corrects.
- Prevents: two live invoices for one month; a buyer billed twice.
- Test: integration `OneCurrentInvoicePerCustomerMonth`.
- Source: billing several contracts together on one invoice is accepted [NTA-66]; the monthly shape is a design
  choice, following monthly billing periods in the retail terms [SB-20].

**I2. The qualified-invoice items.**
- Rule: an issued invoice shows the six items the Q&A lists [NTA-1]:
  1. the seller's name and registration number: `Tenant.LegalName`, `Tenant.RegistrationNumber`;
  2. the date of supply: the billing month as a period, for example 2026-11-01 to 2026-11-30, as in the Q&A's own
     monthly example [NTA-57];
  3. what was supplied: `InvoiceLine.Description`;
  4. the total per tax rate, and the rate: `InvoiceTaxLine.TaxableAmountYen`, `TaxRatePercent`;
  5. the tax per rate: `InvoiceTaxLine.TaxYen`;
  6. the buyer's name: `Customer.Name`.

  The approval refuses a draft with an item empty: it fails with `MissingItems`, naming each empty item, and writes
  nothing. Empty means a name, a registration number or a line's description that is empty or only white space, an
  invoice with no line, or a line whose tax rate has no tax line. An amount of 0 yen is a figure, not an empty item,
  and the period always stands, since every invoice has its billing month.
- Invariant: an invoice cannot be issued with any of these empty.
- Prevents: an invoice the buyer cannot use for its input-tax credit.
- Test: integration `IssuedInvoiceHasQualifiedItems` (checks the body of `GET /t/{key}/invoices/{id}`),
  `ApprovingWithAnItemEmptyIsRefused`.
- Source: [NTA-1].

**I3. Approval issues the invoice.**
- Rule: the approval command takes an invoice id and the approver's name, writes one `Approval` with the current UTC
  time, and so issues the invoice. The issue date shown is the JST date of `ApprovedAtUtc`. Approving an invoice that
  already has an approval fails and writes nothing. The approver's name is
  1 to 200 characters and not only white space; another fails with `InvalidInput` and writes nothing. Approving a
  draft whose run is not its customer's month's latest run when the approval reads it (rule I5; a run tied for the
  latest is not it) fails with `StaleRun` and writes nothing; a run committed after that read is not seen, and makes
  the issued invoice one to correct (rule I5). The checks run in this order, and the first that fails answers: the
  name (`InvalidInput`), the invoice in the tenant (`NotFound`), its approval (`AlreadyApproved`), its run
  (`StaleRun`), its items (`MissingItems`, rule I2).
- Invariant: every issued invoice has exactly one approval, naming who and when.
- Prevents: an invoice sent with no record of who approved it.
- Test: integration `ApprovalRecordsWhoAndWhen`, `SecondApprovalRefused`, `ApprovingAStaleDraftIsRefused`; unit
  `ApprovalInputRefused`.
- Source: design choice, following the approval step billing teams run before an invoice goes out, with the name and
  time kept as its audit record.

**I4. An issued invoice never changes.**
- Rule: an invoice with an approval, its lines, its tax lines and the approval are never updated or deleted. Before
  approval, the invoicing command may delete its own draft and build a new one from a new run.
- Invariant: the rows of an issued invoice read the same at any later time.
- Prevents: an issued document edited in place, so the seller's copy no longer matches what the buyer received.
- Test: integration `IssuedInvoiceRowsUnchangedAfterLaterCommands` (runs every command after issue and compares every
  row); integration `IssuedInvoiceCannotBeDeleted`.
- Source: the seller keeps copies of what it issued for seven years from a date after the period [NTA-79]; this
  model keeps them for good.

**I5. A correction is a new issue.**
- Rule: to correct an issued invoice (a meter value corrected after issue, for example), the reading command appends
  the corrected value, the settlement command runs the same customer and month again, and the invoicing command builds
  a new invoice from that run with `CorrectsInvoiceId` set to the current invoice; in this model the seed job and the
  tests run these commands. It restates every item in full, with the next number in the month.
  Once approved it becomes the current invoice, and the one it corrects reads as superseded. Only the current invoice
  can be corrected, and only from the month's latest run: invoicing an older run fails with `StaleRun`.
  The month's latest run is the one with the greatest `CreatedAtUtc`; when two or more runs share it, none is the
  latest, and invoicing any of them fails with `StaleRun` until a run with a greater `CreatedAtUtc` is written.
  At most one invoice corrects any one invoice: the database refuses a second invoice, draft or issued, whose
  `CorrectsInvoiceId` names an invoice that another invoice already names, so the chain cannot branch, whatever
  writes it while the database checks its keys. The database holds no more of the chain than that: it does not
  refuse a cycle, or a correction naming another customer's or another month's invoice of its own tenant (one naming
  another tenant's invoice is refused by rule T1). The commands hold those: the invoicing command writes each new
  invoice naming the current invoice of its own customer and month, an invoice already written, and no command
  changes `CorrectsInvoiceId` once it is written.
- Invariant: the corrected invoice's rows are unchanged; the chain has no branches and no cycles.
- Prevents: a correction that rewrites history; two corrections of one invoice both live.
- Test: integration `CorrectionLeavesOriginalUnchanged`; `OnlyCurrentInvoiceCanBeCorrected` (after two corrections,
  each new invoice's `CorrectsInvoiceId` names the invoice current at that moment, never a superseded one);
  `StaleRunRefused`; `SecondCorrectionOfOneInvoiceIsRefused` (a second invoice naming an invoice that another invoice
  already names, written outside the commands, is refused by the database, the table's rows unchanged, and the
  invoicing command's own corrections still pass).
- Source: a seller who finds an error must issue a corrected qualified invoice [NTA-32], for example a document that
  restates all items with the error corrected [NTA-33]. The other accepted forms are not modelled (section 11).

**I6. A settlement run never changes.**
- Rule: a run and its intervals and allocations are written once. A later run for the same month is a new row; an
  invoice keeps pointing at the run it priced.
- Invariant: an issued invoice's lines can be recomputed from its own run's allocations and the unit prices and rate
  copied onto its lines, with the same result.
- Prevents: an issued invoice that can no longer be explained because the data under it moved.
- Test: integration `InvoiceRecomputesFromItsRun`.
- Source: design choice, because an issued invoice must stay explainable after a reading is corrected (rule I5).

**I7. Registration numbers are synthetic and cannot be a company's.**
- Rule: the seed data uses `T0000000000001` and `T0000000000002`.
- Invariant: every `RegistrationNumber` is `T` followed by 13 digits, the first of them 0.
- Prevents: a demo invoice carrying a real business's number.
- Test: unit `SeedRegistrationNumbersAreSynthetic`.
- Source: a corporation's registration number is `T` plus its corporate number [NTA-18], whose leading digit is a
  check digit from 1 to 9 [CAB-35], so a leading 0 is never a corporation's number. For other registrants the Q&A
  publishes no structure beyond 13 digits [NTA-18], so the seller names are also marked synthetic in the seed data.

## 7. Tenancy

**T1. Every query is scoped to the tenant in the URL.**
- Rule: the tenant is resolved from the route segment `/t/{key}/`. Every tenant-owned record carries `TenantId`, and
  every query on one is filtered by the resolved tenant (an EF Core global query filter). The commands take the
  tenant as their first input, are filtered the same way, and write only that tenant's rows. The database holds part
  of that line on its own, since the query filter does not filter writes: no row joins two tenants' rows. A
  reference is a field of section 2 that holds another record's `Id`; a row's own `TenantId` is not one, since
  `Tenant` is not a tenant-owned record. Each reference names the other record by its `Id` together with the row's
  own `TenantId`, so a row of one tenant that names a row of another is refused when it is written, whichever code
  writes it, while the database checks its keys; and the designated site a contract names is one of that contract's
  own sites, so a contract naming another contract's site is refused the same way.
- Invariant: no response or write for tenant A reads or changes a row whose `TenantId` is tenant B's; the database
  holds no row of tenant A that names a row of tenant B, and no contract whose designated site is another contract's,
  while it checks its keys.
- Prevents: one retailer seeing, or invoicing from, another retailer's customers and meter data; a write outside the
  commands, or a command's mistake, joining one tenant's rows to another's: the query filter does not filter writes.
- Test: isolation `CrossTenantLeak` (below); integration `ReferenceAcrossTenantsIsRefused` (for each reference, a row
  written outside the commands under tenant A that names tenant B's record, and a contract naming a site of another
  contract of its own tenant as its designated site, each refused by the database, the table's rows unchanged).
- Source: design choice, following the common shared-database pattern: a tenant column on every row and a filter on
  every query, and the tenant's id in every reference, so the database refuses what the filter does not see.

**T2. Another tenant's record is not found.**
- Rule: asking tenant A's routes for a record id that belongs to tenant B returns 404, the same response as for an id
  that does not exist. A command for tenant A given tenant B's id fails as not found and writes nothing.
- Invariant: a response does not reveal whether an id exists in another tenant.
- Prevents: probing ids across tenants.
- Test: isolation `CrossTenantLeak`: seeds both tenants on SQL Server, requests every read route of tenant A with
  every id of tenant B, and runs every command of tenant A with tenant B's ids; expects 404 or not-found each time and
  no changed row.
- Source: design choice, following the common practice of answering "not found" rather than "forbidden", so ids cannot
  be probed.

**T3. Tenants differ by configuration only.**
- Rule: any contract may use fixed ratios or none, and either remainder mode. The seed job configures tenant A's
  contracts without fixed ratios and with `LargestRemainder`, and tenant B's with fixed ratios for every site and month
  and with `DesignatedSite`. No code path branches on which tenant it serves.
- Invariant: the same scenario seeded under either tenant settles and invoices to the same quantities and amounts.
- Prevents: per-tenant code that the tests of one tenant never reach.
- Test: integration `ConfigurationNotTenantDecidesResult` (seeds tenant B's scenario under tenant A and compares).
- Source: design choice, because tenants that differ by data can be added without code.

## 8. Invariants and their tests

| Invariant | Rule | Kind | Test |
|---|---|---|---|
| Σ a_i + S = G each half-hour; all whole and non-negative | E1 | property | `EnergyConservedPerHalfHour`, `AllQuantitiesWholeAndNonNegative` |
| Proportional share within 1 Wh of exact | E2 | property | `ProportionalShareWithinOneWh`, `NoConsumptionNoShare` |
| Fixed share ignores other sites; ratios all-or-none, sum 1 | E3 | property, unit | `FixedShareIgnoresOtherConsumption`, `RatiosNotSummingToOneRefused`, `PartialFixedRatiosRefused` |
| Integerising sums exactly; remainder by mode; order-free | E4 | property | `IntegeriseSumsExactly`, `LargestRemainderWithinOne`, `DesignatedSiteTakesWholeRemainder`, `ResultIndependentOfSiteOrder` |
| 0 ≤ a_i ≤ C_i; no surplus while short (proportional) | E5 | property | `ShareCappedAtConsumption`, `NoSurplusWhileSitesShort` |
| Surplus recorded, not invoiced; fixed excess to surplus | E6 | property | `SurplusRecordedNotInvoiced`, `FixedRatioExcessGoesToSurplus` |
| PPA + top-up = consumption per site and month | E7 | property | `PpaPlusTopUpEqualsConsumption` |
| Line amount = floor of exact | M1 | property, anchor | `LineAmountIsFloorOfExact`, `AnchorInvoice` |
| Tax once per rate on the total, rounded down | M2 | property, anchor | `TaxOncePerRate`, `AnchorInvoice` |
| Total = lines + tax | M3 | property | `TotalEqualsLinesPlusTax` |
| Half-hours aligned, UTC, 48 per JST day | H1, H2 | property, unit, integration | `IntervalsAlignToHalfHours`, `NovemberHas1440HalfHours`, `MonthBoundaryIsUtc15`, `EachIntervalInOneMonth`, `IntervalsRoundTripAsUtc` |
| Incomplete data writes nothing | H3 | integration | `RunWithMissingReadingWritesNothing` |
| One current invoice per customer and month | I1 | integration | `OneCurrentInvoicePerCustomerMonth` |
| Qualified items present; none empty at approval | I2 | integration | `IssuedInvoiceHasQualifiedItems`, `ApprovingWithAnItemEmptyIsRefused` |
| One approval, who and when | I3 | integration, unit | `ApprovalRecordsWhoAndWhen`, `SecondApprovalRefused`, `ApprovingAStaleDraftIsRefused`, `ApprovalInputRefused` |
| Issued rows never change | I4 | integration | `IssuedInvoiceRowsUnchangedAfterLaterCommands`, `IssuedInvoiceCannotBeDeleted` |
| Correction is a new issue; one chain; latest run only | I5 | integration | `CorrectionLeavesOriginalUnchanged`, `OnlyCurrentInvoiceCanBeCorrected`, `StaleRunRefused`, `SecondCorrectionOfOneInvoiceIsRefused` |
| Invoice recomputes from its run | I6 | integration | `InvoiceRecomputesFromItsRun` |
| Synthetic registration numbers | I7 | unit | `SeedRegistrationNumbersAreSynthetic` |
| No cross-tenant read or write | T1, T2 | isolation | `CrossTenantLeak` |
| No row names another tenant's row; a contract's designated site is one of its own sites | T1 | integration | `ReferenceAcrossTenantsIsRefused` |
| Configuration, not tenant, decides results | T3 | integration | `ConfigurationNotTenantDecidesResult` |
| No public write route | R1 | integration | `PublicRoutesAreReadOnly` |
| Each command writes only its own records | R2 | integration | `CommandsWriteOnlyTheirRecords` |
| Section 2 matches the EF Core model | R3 | model conformance | `SpecRecordsMatchModel` |
| Only data routes read the database; noindex on every response; a paused database is never 500 | R4 | unit, integration | `HealthNeverTouchesTheDatabase`, `PausedDatabaseAnswers503`, `CappedConnectIsRetriedWithinTheBudget`, `RobotsTxtAndUnknownPathReadNoDatabase`, `EveryResponseIsNoindex`, `LaterAttemptGetsAFreshConnect` |
| At most 30 data requests per client address in 60 seconds, 429 past it; a client-written `X-Forwarded-For` never chooses the address; `/health` and `/robots.txt` not limited | R5 | integration | `DataRoutesAnswer429PastTheLimit`, `EachClientIpHasItsOwnLimit`, `ClientWrittenForwardedForDoesNotChooseThePartition`, `HealthIsNotRateLimited` |
| Only the configured page origin is allowed across origins, on every data-route answer, with `Retry-After` exposed; another origin gets no CORS header | R6 | integration | `PageOriginIsAllowedOnEveryDataAnswer`, `OtherOriginGetsNoCorsHeaders` |
| Section 9.1 by hand: tenant A, tie, surplus | E1, E2, E4, E5 | anchor | `AnchorTenantA` |
| Section 9.2 by hand: tenant B, cap, surplus | E1, E3, E4, E5, E6 | anchor | `AnchorTenantB` |
| Section 9.3 by hand: lines, tax on the total | M1, M2, M3 | anchor | `AnchorInvoice` |
| Pinned run per tenant unchanged | all | pinned run | `PinnedRunTenantA`, `PinnedRunTenantB` |

## 9. Worked examples

Computed by hand from the rules above, not with the code; the anchor tests `AnchorTenantA`, `AnchorTenantB` and
`AnchorInvoice` assert these numbers (section 10). All data is synthetic.

### 9.1 Tenant A: one half-hour, proportional, largest remainder

Half-hour starting 2026-11-10 12:00 JST, stored as `2026-11-10T03:00:00Z`. G = 1,000 Wh. Sites S01, S02, S03 consume
400, 700 and 200 Wh: ΣC = 1,300 Wh, more than G.

| Site | C_i | G × C_i | ÷ 1,300: f_i, remainder | a'_i | a_i | t_i |
|---|---|---|---|---|---|---|
| S01 | 400 | 400,000 | 307, 900 (307 × 1,300 = 399,100) | 308 | 308 | 92 |
| S02 | 700 | 700,000 | 538, 600 (538 × 1,300 = 699,400) | 538 | 538 | 162 |
| S03 | 200 | 200,000 | 153, 1,100 (153 × 1,300 = 198,900) | 154 | 154 | 46 |

Σ f_i = 998, so k = 2 leftover Wh go to the two largest remainders, S03 (1,100) and S01 (900). Σ a_i = 1,000 = G,
S = 0. Top-up is C_i − a_i.

A tie: G = 1,000 Wh and three sites of 500 Wh each. Each G × C_i = 500,000 = 333 × 1,500 + 500; Σ f_i = 999, k = 1,
all remainders equal, so the lowest code takes it: S01 334, S02 333, S03 333.

A surplus: G = 1,500 Wh, same consumption as the first table. The remainders are 700, 900 and 1,000 (f_i 461, 807,
230), so a'_i = 461, 808, 231, each at least its C_i; the cap gives 400, 700, 200, and S = 1,500 − 1,300 = 200 Wh.

### 9.2 Tenant B: one half-hour, fixed ratios, designated site

November 2026 ratios: S01 0.50, S02 0.30, S03 0.20 (sum 1.00); designated site S01. G = 1,001 Wh. Consumption: S01
600, S02 250, S03 400 Wh.

| Site | r_i | e_i = G × r_i | a'_i | C_i | a_i = min(a'_i, C_i) | t_i | Excess |
|---|---|---|---|---|---|---|---|
| S01 | 0.50 | 500.5 | 1,001 − 300 − 200 = 501 | 600 | 501 | 99 | 0 |
| S02 | 0.30 | 300.3 | floor = 300 | 250 | 250 | 0 | 50 |
| S03 | 0.20 | 200.2 | floor = 200 | 400 | 200 | 200 | 0 |

Σ a'_i = 1,001 = G. After the cap, Σ a_i = 951, so S = 1,001 − 951 = 50 Wh: S02's excess goes to surplus, not to
S03, which is still 200 Wh short and takes that as top-up.

### 9.3 One invoice: lines, and tax once on the total

A customer's month totals (synthetic), PPA at ¥18.40/kWh and top-up at ¥24.85/kWh, both tax-exclusive, tax at 10%.
"Exact" is the line's value before any rounding, Wh ÷ 1,000 × price; the amount is exact rounded down.

| Site | Line | Wh | Exact (¥) | Amount (¥) | 10% of amount |
|---|---|---|---|---|---|
| S01 | PPA | 12,345,678 | 12,345.678 × 18.40 = 227,160.4752 | 227,160 | 22,716.0 |
| S01 | Top-up | 2,104,321 | 2,104.321 × 24.85 = 52,292.37685 | 52,292 | 5,229.2 |
| S02 | PPA | 8,765,432 | 8,765.432 × 18.40 = 161,283.9488 | 161,283 | 16,128.3 |
| S02 | Top-up | 987,655 | 987.655 × 24.85 = 24,543.22675 | 24,543 | 2,454.3 |
| S03 | PPA | 5,432,109 | 5,432.109 × 18.40 = 99,950.8056 | 99,950 | 9,995.0 |
| S03 | Top-up | 3,210,987 | 3,210.987 × 24.85 = 79,793.02695 | 79,793 | 7,979.3 |

- Taxable amount at 10%: 227,160 + 52,292 + 161,283 + 24,543 + 99,950 + 79,793 = **¥645,021**.
- Tax, once on the total: floor(645,021 × 10 / 100) = floor(64,502.1) = **¥64,502**.
- Total: 645,021 + 64,502 = **¥709,523**.
- Per line, which the rule forbids: 22,716 + 5,229 + 16,128 + 2,454 + 9,995 + 7,979 = ¥64,501, one yen less. The
  fractions dropped per line (0.0 + 0.2 + 0.3 + 0.3 + 0.0 + 0.3 = 1.1 yen) add up to a whole yen that only the
  once-per-rate computation keeps.

## 10. Testing rule

Numbers that are wrong often fail silently: a total off by one yen looks like a total. So:

- **Tests are sorted into named kinds:** unit; property (FsCheck, generated inputs against an invariant); anchor (a
  worked example computed by hand); pinned run; integration (SQL Server in a container through Testcontainers);
  isolation (the cross-tenant test); model conformance. Each test carries its kind as an xUnit trait with key
  `Kind`, and the test report, the summary of the repository's GitHub Actions test job, counts passes per kind.
- **Anchors are computed by hand from the cited source, or from this document's rules where the rule is a design
  choice,** never with the code's own formula, and their arithmetic is shown (section 9). The anchors are scored
  beside the property tests, and the pass count of each is quoted in the test report.
- **One pinned run per chain:** for each tenant, the seed job's full chain (readings, run, invoice, approval,
  correction) with its outputs pinned in a checked-in JSON file beside the pinned-run tests: each site's month totals
  (consumption, PPA and top-up Wh), the surplus, and every invoice's lines, tax lines and total. A pinned value is
  changed only in a pull request that says why the numbers moved. The demo month's file,
  `src/PpaSettlement.Web/src/demo/demo-month.json`, is pinned too: a pinned-run test compares the whole of it with the
  seeded database.
- **The records in section 2 are checked against the EF Core model** (rule R3), and **each command writes only its own
  records** (rule R2).
- **The time model is explicit** (section 3), and tests build instants in UTC, never from the machine's local time.
- **Tests never reach live state:** no test connects to the deployed database, Key Vault or any Azure resource.
  Integration tests use a SQL Server container only; no in-memory database provider stands in for SQL Server.

## 11. What is simplified, and why

- **One contract per customer, one plant per contract, and a fixed set of sites.** A real retailer has customers with
  several contracts, and sites that open or close mid-contract. The rules above would hold per contract; the invoice
  would gather several contracts' lines, as the Q&A allows [NTA-66].
- **Fixed ratios are all or none in a month.** The general rule would let some sites carry a fixed ratio while the
  rest share the remainder proportionally. Mixed months add a second remainder and a zero-consumption case for little
  that the two tenants show.
- **Whole Wh, not whole kWh.** High-voltage billing rounds each half-hourly value to 1 kWh, half up [SB-4.3]. The
  model keeps whole Wh, so it conserves energy at a finer unit; switching units would change the anchors, not the
  rules.
- **Readings are complete, and corrected only by a new version.** Real meter data includes estimates and missing
  values. Here a run refuses incomplete data (rule H3), and a corrected value is a new reading version that a
  correction run (rule I5) carries to a new invoice.
- **One tax rate.** Electricity is taxed at the standard 10% rate; the rules and the tax lines are written per rate.
- **Corrections only as full reissues.** The Q&A also accepts, for example, a document tied to the original that
  shows only what changed [NTA-33]; other forms are not modelled.
- **No authentication.** The live deployment is read-only, and the tenant is chosen in the URL. Approval is a command
  with the approver's name as given; a real system would take it from a signed-in user.
- **Flat prices.** One PPA price and one top-up price per contract; no demand charge, fuel-cost adjustment, time of
  use or levy.
- **Synthetic parties.** All names and numbers are invented; registration numbers start with 0 (rule I7).

## 12. Sources

Read on 2026-12-10; for rule R5, [APPSVC-CONTAINER] to [RUNTIME-FW], on 2026-12-18; for rule R6, [ASPNET-CORS], on
2026-12-21.
Labels are cited in the rules above. English lines are the agents' readings, checked against the source, not
translations of record. Japanese quotes are given without the spaces that PDF text extraction inserts between
Japanese characters and digits; the items of [NTA-1] are separated by a space where the source breaks lines.

**National Tax Agency, 消費税の仕入税額控除制度における適格請求書等保存方式に関するＱ＆Ａ** (revised 令和８年５月),
https://www.nta.go.jp/taxes/shiraberu/zeimokubetsu/shohi/keigenzeiritsu/pdf/qa/01-01.pdf. The Internet
Archive's copy of 2026-11-14:
https://web.archive.org/web/20261114211641/https://www.nta.go.jp/taxes/shiraberu/zeimokubetsu/shohi/keigenzeiritsu/pdf/qa/01-01.pdf.
Read from the archived copy on 2026-12-10; every quote checked against the live document, the same edition, on
2026-12-12.

- **[NTA-1]** 問1, the items of a qualified invoice.
  - Quote: 「① 適格請求書発行事業者の氏名又は名称及び登録番号 ② 課税資産の譲渡等を行った年月日 ③ 課税資産の譲渡等に係る資産又は役務の内容…④ 課税資産の譲渡等の税抜価額又は税込価額を税率ごとに区分して合計した金額及び適用税率 ⑤ 税率ごとに区分した消費税額等…⑥ 書類の交付を受ける事業者の氏名又は名称」
  - Reading: (1) the issuer's name and registration number; (2) the date of the supply; (3) what was supplied;
    (4) the tax-exclusive or tax-inclusive total per rate, and the rate; (5) the consumption tax and local
    consumption tax per rate; (6) the recipient's name.
- **[NTA-18]** 問18, the registration number.
  - Quote: 「「Ｔ」（ローマ字）＋法人番号（数字13桁）」
  - Reading: "T" followed by the corporate number (13 digits).
- **[NTA-32]** 問32, an error in an issued invoice.
  - Quote: 「記載事項に誤りがあったときは、買手である課税事業者に対して、修正した適格請求書、適格簡易請求書又は適格返還請求書を交付しなければなりません」
  - Reading: where an item was wrong, the seller must issue a corrected qualified invoice (or corrected simplified
    invoice or return invoice) to a buyer that is a taxable business.
- **[NTA-33]** 問33, how a corrected invoice is issued.
  - Quote: 「誤りがあった事項を修正し、改めて記載事項の全てを記載したものを交付する方法」
  - Reading: one way is to correct the wrong item and issue a document that states all the items again.
  - Quote: 「当初に交付したものとの関連性を明らかにし、修正した事項を明示したものを交付する方法」
  - Reading: another is to issue a document that shows its link to the original and states the corrected items.
- **[NTA-57]** 問57, rounding the tax.
  - Quote: 「一の適格請求書につき、税率ごとに１回の端数処理を行う必要があります」
  - Reading: the fraction of a yen is rounded once per qualified invoice per tax rate.
  - Quote: 「切上げ、切捨て、四捨五入などの端数処理の方法については、任意の方法とすることができます」
  - Reading: the method of rounding, such as rounding up, down or half up, is the seller's choice.
  - Quote: 「個々の商品ごとに消費税額等を計算し、１円未満の端数処理を行い、その合計額を消費税額等として記載することは認められません」
  - Reading: computing the tax per item, rounding each, and stating their sum as the tax is not accepted.
  - The answer's own example is a monthly invoice headed 「10月分（10/1～10/31）」 ("for October, 10/1 to 10/31").
- **[NTA-66]** 問66, several contracts on one invoice.
  - Quote: 「事業所ごとに締結した契約に基づき課税資産の譲渡等を行っているとしても、その課税資産の譲渡等に係る対価の額を請求書内で合計し、適格請求書の記載事項（課税資産の譲渡等に係る税抜価額又は税込価額）とすることは何ら問題ありません」
  - Reading: even where supplies are made under a separate contract for each of a customer's sites, totalling their
    prices within one invoice and stating that total as the invoice's item is no problem at all.
- **[NTA-79]** 問79, keeping copies.
  - Quote: 「交付した日又は提供した日の属する課税期間の末日の翌日から２月を経過した日から７年間」
  - Reading: for seven years from the day two months have passed since the day after the end of the tax period in
    which it was issued or provided.

**Cabinet Order, 行政手続における特定の個人を識別するための番号の利用等に関する法律施行令**, article 35 (法人番号の構成),
e-Gov, https://laws.e-gov.go.jp/law/426CO0000000155 (read through the e-Gov law API, version in force 2026-07-10).

- **[CAB-35]**
  - Quote: 「十二桁の番号（以下この条において「基礎番号」という。）及びその前に付された一桁の検査用数字（…一から九までの整数をいう。）により構成される」
  - Reading: a corporate number is a 12-digit base number preceded by one check digit, an integer from 1 to 9.

**SB Power, 電気需給約款［高圧・特別高圧］** (effective 令和8年12月1日),
https://www.softbank.jp/business/service/other/energy/pdf/cidna-high-p-terms.pdf.

- **[SB-3.15]** article 3(15).
  - Quote: 「料金単価および基準単価には消費税等相当額を含みます。」
  - Reading: unit prices and base unit prices include consumption tax.
- **[SB-4.3]** article 4(3).
  - Quote: 「使用電力量（供給地点における30分ごとの接続供給電力量およびその合計値を含みます。）の単位は、1キロワット時とし、その端数は、小数点以下第1位で四捨五入いたします。」
  - Reading: energy used, including each supply point's half-hourly energy and its total, is in units of 1 kWh,
    rounded half up at the first decimal place.
- **[SB-4.5]** article 4(5).
  - Quote: 「電気料金その他の計算における合計金額の単位は、1円とし、その端数は、切り捨てます。」
  - Reading: total amounts in the calculation of charges and the like are in whole yen, the fraction truncated.
- **[SB-20]** article 20(1).
  - Quote: 「料金の算定期間の使用電力量は、30分ごとの使用電力量を、料金の算定期間…において合計した値といたします。」
  - Reading: the billing period's energy is the sum of the half-hourly energy over the billing period.

**Looop, 電気需給約款【関西電力管内・取次】** (high voltage; the edition of 2019-06-01, not checked against later
terms), https://looop-denki.com/high-v/contract/images/pdf/highv_yakkan_kansai_190601.pdf.

- **[LP-4.4]** article 4(4).
  - Quote: 「消費税が課される金額及び消費税等相当額の単位はそれぞれ1円とし、その端数はそれぞれ切り捨てます。」
  - Reading: where tax is added, the taxable amount and the tax are each in whole yen, each fraction truncated.

**Kansai Transmission and Distribution, 託送供給等約款** (effective 2026-11-01),
https://www.kansai-td.co.jp/consignment/agreement/pdf/20261101_tsyakkan.pdf.

- **[KTD-31]** article 31(31)ロ, splitting one supply point between two suppliers.
  - Quote: 「需要追随供給者に係る電力量＝供給地点で計量された電力量－ベース電力量」
  - Reading: the load-following supplier's energy is the metered energy minus the base energy.

**JPEA and Energy Policy Institute, 需要家主導による太陽光発電導入促進に関する調査 報告書** (2023-03),
https://www.jpea.gr.jp/wp-content/uploads/%E9%9C%80%E8%A6%81%E5%AE%B6%E4%B8%BB%E5%B0%8E%E3%81%AB%E3%82%88%E3%82%8B%E5%A4%AA%E9%99%BD%E5%85%89%E7%99%BA%E9%9B%BB%E5%B0%8E%E5%85%A5%E4%BF%83%E9%80%B2%E3%81%AB%E9%96%A2%E3%81%99%E3%82%8B%E8%AA%BF%E6%9F%BB%E5%A0%B1%E5%91%8A%E6%9B%B8.pdf.

- **[JPEA-14]** PDF page 14.
  - Quote: 「PPAによる電力供給と、部分供給を同一の小売事業者がセットで実施しなければ実質的に成立しない。」
  - Reading: in practice it only works if the same retailer provides both the PPA supply and the partial (top-up)
    supply.
- **[JPEA-15]** PDF page 15.
  - Quote: 「余剰電力は卸市場へ売電するためプライスリスクあり」
  - Reading: the surplus is sold on the wholesale market, so there is price risk.

**Renewable Energy Institute, コーポレートPPA 日本の最新動向 2026年版** (Japanese edition, 2026-03),
https://www.renewable-ei.org/pdfdownload/activities/REI_JPCorporatePPA_2026.pdf.

- **[REI-10]** PDF page 10.
  - Quote: 「フィジカルPPAによる供給分と別途調達する不足分で個別に価格を設定する場合と、両方を合わせて同じ固定価格で契約する場合がある。」
  - Reading: the PPA supply and the separately procured shortfall may be priced separately, or both under one fixed
    price.
- **[REI-25]** PDF page 25.
  - Quote: 「余剰分の電力は小売電気事業者が環境価値のない電力として他の需要家に販売。」
  - Reading: the retailer sells the surplus to other customers as power without environmental value.

**Enedis, Modèle de convention Enedis / PMO relative à la mise en œuvre d'une opération d'autoconsommation
collective**, Enedis-MOP-CF_037E version 2 (applies from 01/10/2026), https://www.enedis.fr/media/1881/download.
French collective self-consumption: an analogue, not a corporate PPA.

- **[EN-4.1]** section 4.1.
  - Quote: "Soit elle opte pour des Coefficients de Répartition Statiques qu’elle détermine elle-même"
  - Reading: or the organiser opts for static allocation coefficients that it sets itself.
- **[EN-5.1.2]** section 5.1.2.
  - Quote: "Enedis calcule les Coefficients de Répartition de la production autoconsommée, à chaque Pas de Mesure, au prorata de la consommation de chacun des consommateurs, dans la limite de leur quantité d’électricité consommée."
  - Reading: by default (failing other coefficients), Enedis computes the allocation coefficients at each metering
    interval, in proportion to each consumer's consumption, up to the quantity each consumed.
- **[EN-5.2.1]** section 5.2.1.
  - Quote: "la quantité de production affectée à un Consommateur participant à l’opération d’autoconsommation ne peut être supérieure au soutirage physique mesuré au PRM du Consommateur."
  - Reading: the production allocated to a consumer may not exceed the consumption metered at its delivery point.
  - Quote: "La Part d’Electricité de Complément relevant du fournisseur correspondant à la différence entre"
  - Reading: the complementary supply, the supplier's part, is the difference between the consumer's metered
    consumption and its self-consumed share.
- **[EN-11.7]** section 11.7.1.
  - Quote: "Si la quantité totale affectée à un Consommateur par les Producteurs dépasse son niveau de consommation, alors le solde à écrêter pour ce Consommateur devient du surplus de l’opération"
  - Reading: if the total allocated to a consumer exceeds its consumption, the clipped excess becomes the operation's
    surplus.

**Orden TED/1247/2021** (Spain, BOE-A-2021-18706, 2021-11-16), amending annex I of Real Decreto 244/2019,
https://www.boe.es/boe/dias/2021/11/16/pdfs/BOE-A-2021-18706.pdf. Spanish collective self-consumption: an analogue.

- **[BOE]**
  - Quote: "sea la unidad para cada hora del periodo de facturación"
  - Reading: the coefficients must sum to one for every hour of the billing period.
  - Quote: "con un solo valor para cada uno de ellos"
  - Reading: where all participants choose constant coefficients for the whole year, they must send a file with a
    single value for each consumer.

**Elexon, BSC Change Proposal CP1464, "Requiring HH consumption data to be processed to appropriate precision"**
(form dated 2016-05-17),
https://assets.elexon.co.uk/wp-content/uploads/sites/11/2016/06/28162437/CP1464-Proposal-Form.pdf. Great Britain's
settlement body.

- **[ELX]** In English; no reading needed.
  - Quote: "Consumption could be lost in the rounding process"

**Microsoft Learn, Configure a custom container for Azure App Service** (updated 2026-12-18),
https://learn.microsoft.com/en-us/azure/app-service/configure-custom-container.

- **[APPSVC-CONTAINER]** "Detect HTTPS session". In English; no reading needed.
  - Quote: "App Service terminates TLS at the front ends."

**Microsoft Learn, Configure ASP.NET Core apps - Azure App Service** (updated 2026-11-25),
https://learn.microsoft.com/en-us/azure/app-service/configure-language-dotnetcore.

- **[APPSVC-NET]** "Detect HTTPS session".
  - Quote: "In App Service, TLS termination happens at the network load balancers."
  - Quote: "Add private IP address ranges to the known networks, so that the middleware can trust the App Service load
    balancer."
  - Quote, the code's comment and ranges: "These three subnets encapsulate the applicable Azure subnets. At the
    moment, it's not possible to narrow it down further." `::ffff:10.0.0.0` /104, `::ffff:192.168.0.0` /112,
    `::ffff:172.16.0.0` /108.
  - Reading: the ranges are the IPv4-mapped IPv6 forms of `10.0.0.0/8`, `192.168.0.0/16` and `172.16.0.0/12`.

**Microsoft Learn, Configure ASP.NET Core to work with proxy servers and load balancers** (ASP.NET Core 10, updated
2026-12-11), https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0.

- **[ASPNET-PROXY]** "Forwarded headers", "Forward the scheme for Linux and non-IIS reverse proxies" and
  "Troubleshoot". In English; no reading needed.
  - Quote: "This parameter might contain IP addresses and, optionally, port numbers."
  - Quote: "If there are multiple values in a given header, forwarded headers middleware processes headers in reverse
    order from right to left. The default `ForwardLimit` is `1` (one), so only the rightmost value from the headers
    is processed unless the value of `ForwardLimit` is increased."
  - Quote: "Azure App Service doesn't have a universal proxy IP address or CIDR range to add to `KnownProxies` or
    `KnownNetworks`." and "Don't guess addresses or clear both lists by default".

**.NET runtime, `FixedWindowRateLimiter.cs`** (branch `release/10.0`),
https://github.com/dotnet/runtime/blob/release/10.0/src/libraries/System.Threading.RateLimiting/src/System/Threading/RateLimiting/FixedWindowRateLimiter.cs.

- **[RUNTIME-FW]** `CreateFailedWindowLease`.
  - Quote: `int replenishWindow = Math.Max(replenishAmount / _options.PermitLimit, 1);` and
    `return new FixedWindowLease(false, TimeSpan.FromTicks(_options.Window.Ticks * replenishWindow));`
  - Reading: a refused request for one permit, with no queue, gets one whole window as its retry time.

**Microsoft Learn, Enable Cross-Origin Requests (CORS) in ASP.NET Core** (ASP.NET Core 10, updated 2026-12-04),
https://learn.microsoft.com/en-us/aspnet/core/security/cors?view=aspnetcore-10.0.

- **[ASPNET-CORS]** "CORS with named policy and middleware", "Set the exposed response headers" and "How CORS
  works". In English; no reading needed.
  - Quote: "The call to `UseCors` must be placed after `UseRouting`, but before `UseAuthorization`."
  - Quote: "The specified URL must **not** contain a trailing slash (`/`). If the URL terminates with `/`, the
    comparison returns `false` and no header is returned."
  - Quote: "The response headers that are available by default are:" `Cache-Control`, `Content-Language`,
    `Content-Type`, `Expires`, `Last-Modified` and `Pragma`.
  - Quote: "It's up to the client (browser) to enforce CORS. The server executes the request and returns the
    response, it's the client that returns an error and blocks the response."
