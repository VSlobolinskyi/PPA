# Changelog

Each release's work pull requests, grouped by type, newest release first (`CONTRIBUTING.md`, "Versions").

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
