# Changelog

Each release's work pull requests, grouped by type, newest release first (`CONTRIBUTING.md`, "Versions").

## v1.1.2 (2026-12-23)

### Fixes

- fix(domain): refuse to issue an invoice with an empty item

### Documentation

- docs(domain): the approval refuses an invoice with an empty item

## v1.1.1 (2026-12-23)

### Fixes

- fix(web): give the site a browser tab icon

## v1.1.0 (2026-12-23)

### Features

- feat(web): the texts of the site's pages, in English and Japanese
- feat(data): write the demo month's file from the seed job
- feat(web): the site's header, footer, menu and theme switch
- feat(web): show what a correction changed, side by side
- feat(web): Home and Features in place of the start screen
- feat(web): wake the demo's database when a visit opens the site
- feat(web): How it works, and About

### Documentation

- docs(docs): describe the site, and what a visit costs

## v1.0.0 (2026-12-22)

### Fixes

- fix(web): name each customer's invoices link and fix the footer

### Documentation

- docs(docs): describe the finished service

### CI

- ci(ci): limit each job's minutes

## v0.7.0 (2026-12-22)

### Features

- feat(api): name the invoice's customer; loopback page origin in dev
- feat(web): show a customer's invoices of a month, and each invoice
- feat(web): show the settlement run behind an invoice

### Tests

- test(web): test the built page end to end against the API

### Documentation

- docs(docs): the live line leads with the page's URL
- docs(docs): say what the live page shows now

## v0.6.0 (2026-12-21)

### Features

- feat(web): the page's own project, fetch layer and CI checks
- feat(api): allow the page's origin alone on the data routes
- feat(web): add the page's screens, read states and language switch
- feat(infra): the page on a Free Static Web App, deployed after the API

### Documentation

- docs(docs): state the CORS rule for the page's origin alone

## v0.5.1 (2026-12-20)

### Refactoring

- refactor(data): move the migrations into PpaSettlement.Migrations
- refactor(data): lay out the Data and Api projects by role

### Tests

- test(data): group the integration tests by area, share code in a library

### Documentation

- docs(docs): name the repository's layout as it now stands

### CI

- ci(ci): move the CI scripts to tools/ci/ and name each for what it does

### Chores

- chore(docs): add the MIT licence and drop the .husky/ hooks folder

## v0.5.0 (2026-12-19)

### Features

- feat(data): key every reference by its tenant; one correction an invoice

### Fixes

- fix(data): cap each connect attempt and retry a connect the cap ends

### Tests

- test(api): cross-tenant leak test over the routes and commands
- test(data): configuration, not tenant, decides settlement and invoices
- test(data): guard that a settlement's write leaves other tenants free

### Documentation

- docs(docs): the database refuses cross-tenant rows and a branched chain
- docs(docs): cap each connect attempt, record R5's live header reading

## v0.4.0 (2026-12-19)

### Features

- feat(data): write readings by version, once even when retried
- feat(domain): allocate each half-hour and settle a month by E1 to E7
- feat(data): settle a customer's month into one run
- feat(api): serve a settlement run's month totals per site
- feat(domain): price an invoice: lines floored, tax once per rate
- feat(data): invoice a month's latest run into one draft invoice
- feat(api): serve a draft invoice and a customer's invoices of a month
- feat(api): limit each client address and keep EF Core text out
- feat(domain): issue a draft by its approval; freeze issued rows
- feat(data): correct an issued month with a new draft, numbered next
- feat(api): answer an issued invoice's date, approval, status and chain
- feat(data): seed each tenant's full chain, and pin its outputs

### Fixes

- fix(data): draw a new write key in a reading command's copy
- fix(data): own write keys, typed lost races, one consistent run read

### Documentation

- docs(docs): state that a reading command names each half-hour once
- docs(docs): say how the runbook's database-name command runs on Windows
- docs(docs): state the wake-up 503 measured live on v0.3.1
- docs(docs): name the month's latest run, and a tie
- docs(docs): state a run's consistent read and the lost-race answer
- docs(docs): the README describes the system, not its history
- docs(docs): state the approval's stale-draft refusal and rebuild race
- docs(docs): state the per-address limit on the data routes

### CI

- ci(ci): walk the seeded chain, read the snapshot settings, name routes

## v0.3.1 (2026-12-17)

### Fixes

- fix(api): a connect held while the database wakes answers 503, not 500

## v0.3.0 (2026-12-16)

### Features

- feat(api): telemetry to Application Insights, /health as health check
- feat(api): noindex, tenant cache, wake-up retries, allowance alert
- feat(infra): Key Vault with a demonstration value read by identity
- feat(ci): move the database to a new free-tier database, copy compared

### Documentation

- docs(docs): the live URL, and the deployment and its measurements

## v0.2.0 (2026-12-16)

### Features

- feat(infra): the free Azure hosting in Bicep, built and linted on CI
- feat(ci): deploy main to production with deploy.yml and the API image

### Documentation

- docs(docs): SPEC.md's change order and rule R4, the public surface

### CI

- ci(ci): check dotnet-ef by its SHA-512; the leak scan in plain words

## v0.1.0 (2026-12-14)

### Features

- feat(data): map SPEC.md's records, the first migration and JST time
- feat(api): one validated path, problem details, /health, no writes
- feat(data): route tenant, query filter, seed job and customers route
- feat(data): the four commands' shape, and R2's test

### Documentation

- docs: add SPEC.md, the domain rules and their tests (#1)
- docs(docs): record the NTA re-read in SPEC.md (#2)
- docs(docs): say how work branches are deleted on merge
- docs(docs): the README, AGENTS.md and CONTRIBUTING.md's rules

### Build

- build(infra): lay out the solution, test projects and pinned packages

### CI

- ci(ci): run the merge checks and count the test passes per kind
