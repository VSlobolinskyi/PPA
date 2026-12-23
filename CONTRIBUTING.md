# How changes land

Claude Code agents write the code and the documents of this repository from the owner's decisions, and independent
agent reviews judge each change. Commits end with the agent's `Co-Authored-By` trailer, a line of the form
`Co-Authored-By: <the agent> <noreply@anthropic.com>`; for example,
`Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Branches

| Branch        | Role                  | Receives                                                        | Deploys          |
| ------------- | --------------------- | --------------------------------------------------------------- | ---------------- |
| `main`        | production            | release pull requests from `integration`; hotfix pull requests  | to production    |
| `integration` | the release candidate | promotion pull requests from `development`; back-merges from `main` | nothing; runs the release check ("What a merge needs", item 4) |
| `development` | day-to-day work       | work pull requests; back-merges from `main`                     | nothing          |

Nothing is committed directly to these three; every change reaches them by pull request.

GitHub's branch rules hold the three. Each requires `ci.yml`'s checks `build`, `test`, `web`, `e2e`, `leak-scan`,
`migrations`, `bicep`, `actionlint` and `image` to pass; `integration` and `main` also require `promotion`, the
promotion check, which a pull request that is not a promotion (a hotfix, a back-merge) skips, and a skipped check
counts as passed. The branch need not be up to date with its base first. None of the three can be deleted or
force-pushed. No approving review is required: one account opens and merges every pull request, and GitHub lets no
author approve their own; the independent review is the agents' (see "What a merge needs").

Work branches start from `development` and are named `<type>/<short-slug>`, for example
`feat/largest-remainder-allocation`; the types are those of the pull request title below. A hotfix starts from `main`
as `hotfix/<short-slug>`.

## Pull requests

- **Title:** [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/), `type(scope): summary` in the
  imperative, at most 72 characters. Types: `feat`, `fix`, `refactor`, `perf`, `test`, `docs`, `build`, `ci`,
  `chore`. Scopes: `domain`, `api`, `data`, `web`, `infra`, `ci`, `docs`, `release`. A breaking change adds `!` after
  the scope and says what breaks in the body. Promotions use the fixed form `release: <version>`, shown below.
- **Body:** the sections of the template, `.github/pull_request_template.md`: what and why, the `SPEC.md` rules it
  implements or changes (by id), how it was tested, and the risk and the way back.
- **Size:** one concern per pull request.
- **Labels:** one `type:<type>` and one or more `area:<scope>` labels, from the types and scopes above, matching the
  title; `breaking` where it applies.

### How each kind merges

| Pull request                              | Title                              | Merge method  | Then                                                |
| ----------------------------------------- | ---------------------------------- | ------------- | --------------------------------------------------- |
| work branch → `development`               | `type(scope): summary`             | squash        | the work branch is deleted (`--delete-branch`)      |
| `development` → `integration`             | `release: vX.Y.Z-rc.N`             | merge commit  | tag `vX.Y.Z-rc.N` on `integration`                  |
| `integration` → `main`                    | `release: vX.Y.Z`                  | merge commit  | tag `vX.Y.Z` on `main`, GitHub release              |
| `hotfix/*` → `main`                       | `fix(scope): summary`              | squash        | the branch is deleted (`--delete-branch`); tag the next patch version on `main`, GitHub release |
| `main` → `integration`, `main` → `development` | `chore(release): back-merge vX.Y.Z` | merge commit | made right after a hotfix's tag                     |

Promotions and back-merges are never squashed or rebased, so each branch's history is contained in the next one's. A
promotion's body lists the pull requests it carries; it does not use the pull request template. Merges are made with
`gh pr merge`, giving the subject (the title) and a body that ends with the agent's `Co-Authored-By` trailer, so the
commits GitHub writes carry it too. A work or hotfix merge also passes `--delete-branch`, which deletes its branch; a
promotion or a back-merge never does. The repository's automatic deletion of head branches is off: on a promotion it
would try to delete `development` or `integration`, which the branch rules refuse, and with it off a branch is
deleted only by the `--delete-branch` a work or hotfix merge passes. A back-merge with conflicts goes through
a branch `chore/back-merge-vX.Y.Z` made from `main`, with the target merged into it and resolved there, so nothing is
committed to `main` itself; it merges as a merge commit, like any back-merge, never squashed.

### What a merge needs

1. The checks pass, the jobs of `.github/workflows/ci.yml`: the build with every warning an error, and the format
   check; the tests of every kind, with passes and failures counted per kind (see "Testing"); the migrations, as one
   idempotent script applied twice to an empty SQL Server, written by the `dotnet-ef` tool, whose package the job
   checks against its pinned SHA-512 whether or not a migration exists, and compared byte for byte with the script
   committed as `src/PpaSettlement.Migrations/migrations.sql`, so the SQL a pull request shows is the SQL its
   migrations run; and the migrations bundle the deployment runs,
   built for linux-x64 from the lock files and not run; the leak scan over the pushed or proposed
   commits; and the Bicep check, with the Bicep CLI checked against its pinned SHA-256, `infra/main.bicep` and
   `infra/main.bicepparam` compiled, and `infra/main.bicep` and its modules linted with every warning a failure; and
   the workflow lint, every file in `.github/workflows/` checked by actionlint, its archive checked against its pinned
   SHA-256; and the container image, built from the `Dockerfile` and started once, never pushed: `/health` answers
   200 naming the commit, and the process does not run as root; and the page's job, `web`: `src/PpaSettlement.Web`
   installed from its lock file with `npm ci`, linted, type-checked, unit-tested by Vitest and built; and the
   end-to-end job, `e2e`: the built page read in Chromium by Playwright's tests, against the API on a SQL Server in a
   container with the committed migrations and the seed job's data, on every pull request whatever it changes, the
   report and the failed tests' traces kept for 7 days when it fails.
2. On work and hotfix pull requests: an independent review passes. An AI reviewer that did not write the change
   judges it against its request and the `SPEC.md` rules it cites. A failing review is fixed on the same branch and
   reviewed again on the new commits.
3. On promotions to `integration` and `main`: no commit of `main` other than a merge commit is missing from the head
   (a CI check: `git rev-list --no-merges origin/main ^HEAD` is empty). A hotfix is a squashed commit, so a missed
   back-merge stops the promotion; release merge commits are ignored. `HEAD` is the pull request's head commit
   (`github.event.pull_request.head.sha`), not GitHub's merge ref, and the job fetches `main` in full.
4. On a promotion to `main`: the release check on `integration` passes. The release check is the run of `ci.yml`
   on the push a promotion's merge makes to `integration`: `build`, `test`, `web`, `e2e`, `leak-scan`,
   `migrations`, `bicep`, `actionlint` and `image` on that exact commit, so every suite, and the migrations applied to
   a scratch database when one exists (`promotion` runs on pull requests only).

## Versions

[Semantic Versioning](https://semver.org/spec/v2.0.0.html), `0.y.z` until the owner declares 1.0.0, when the service
is complete against `SPEC.md`.

- **What 1.0.0 promises:** the API's public read routes, those of `SPEC.md` section 2 ("The public deployment"), are
  stable: their paths, their parameters, the fields of their answers, as the API answers them at 1.0.0, and their
  status codes. A breaking change to any of them raises the major version. The page's look and texts, the database and
  the code's internal types are not part of the promise.
- **Choosing the version:** since the previous release, any `feat` or breaking change raises the minor version while
  the major is 0 (from 1.0.0, a breaking change raises the major); otherwise `fix`, `perf` or `refactor` raise the
  patch. `docs`, `test`, `ci`, `build` and `chore` alone make no release, except 1.0.0. That version is declared
  once, by the owner; the titles do not compute it, and it needs at least one work pull request since the previous
  release, whatever its type. From then on the titles decide again.
- **Release candidates:** the version is fixed before the first promotion of a release, by its `chore(release):
  prepare vX.Y.Z` pull request (see "Changelog"); that promotion is `rc.1`, each later promotion of the same version
  raises N by one, and a new version starts again at `rc.1`. A later promotion that carries a change raising the
  version further starts that new version at `rc.1`, fixed by a new `chore(release): prepare vX.Y.Z` work pull
  request whose entry replaces the candidate's. Any promotion after the first updates the changelog entry
  first, by a `chore(release)` work pull request: a later promotion of the same version opens once that pull request
  has merged since the previous candidate, its entry then holding the work since the last release.
- **Changelog:** before the first promotion of a version, a work pull request `chore(release): prepare vX.Y.Z` adds
  its entry to `CHANGELOG.md` on `development`: the work pull request titles since the previous release, grouped by
  type, promotions and back-merges left out. A hotfix adds its own entry in its pull request.
- **Tags:** annotated (`git tag -a`), created and pushed first. A release's tag `vX.Y.Z` then gets its GitHub release
  on that tag (`gh release create <tag> --verify-tag`), its notes the changelog entry; a candidate's tag
  `vX.Y.Z-rc.N` gets none.

## Testing

The rule is [`SPEC.md` section 10](SPEC.md#10-testing-rule); this section does not restate it. It names the kinds as
the tests carry them, and how to run each.

Every .NET test carries exactly one xUnit trait `Kind`. Its value is the kind's name in `SPEC.md` section 10, lower
case and hyphenated; the unit test `EveryTestHasOneKind` fails any test without exactly one of these values. The
page's Vitest tests, in `src/PpaSettlement.Web`, and the end-to-end tests, Playwright's in `e2e/`, carry no kind: they
are outside section 10's kinds, which are the service's. The end-to-end tests need Docker running, as the integration
tests do; `AGENTS.md`, "The end-to-end tests", has their commands.

| Trait value (`Kind=`) | `SPEC.md` section 10 name |
|---|---|
| `unit` | unit |
| `property` | property |
| `anchor` | anchor |
| `pinned-run` | pinned run |
| `integration` | integration |
| `isolation` | isolation |
| `model-conformance` | model conformance |

Run every test, or one kind, from the repository's root:

```sh
dotnet test PpaSettlement.slnx
dotnet test PpaSettlement.slnx --filter Kind=<kind>
```

Each kind's command:

```sh
dotnet test PpaSettlement.slnx --filter Kind=unit
dotnet test PpaSettlement.slnx --filter Kind=property
dotnet test PpaSettlement.slnx --filter Kind=anchor
dotnet test PpaSettlement.slnx --filter Kind=model-conformance
dotnet test PpaSettlement.slnx --filter Kind=integration
dotnet test PpaSettlement.slnx --filter Kind=isolation
dotnet test PpaSettlement.slnx --filter Kind=pinned-run
```

The pinned-run tests, `PinnedRunTenantA` and `PinnedRunTenantB`, compare the seed job's chain on the integration
tests' shared database with the values pinned in
`tests/PpaSettlement.IntegrationTests/PinnedRuns/pinned-runs.json`: each run's site totals and surplus, and each
invoice's lines, tax lines and total. A failure names each value that differs and prints the values read. A pinned
value is changed only in a pull request that says why the numbers moved. Two more, in `DemoMonthTests`, hold the demo
month's file, `src/PpaSettlement.Web/src/demo/demo-month.json`, to the same database and to those pinned values.

Integration, isolation and pinned-run tests start SQL Server in a container through Testcontainers, so Docker must be
running for them. On CI the test job runs every test project and writes the passes and failures per kind to the job's
summary.

## Third-party code

Code this repository did not write (packages, GitHub Actions, container images, tools, and the agent tooling that works
on it) is trusted by tier and pinned. The four exceptions are named below: the SDK's roll-forward to later
patches; the `dotnet-ef` tool, which a local `dotnet tool restore` pins by version only (CI checks its hash); the
Static Web Apps deploy action's container image, which the action pulls by a moving tag that its pinned SHA does not
fix; and the end-to-end tests' browser, which `npx playwright install` downloads at the build the Playwright version
names, with no hash this repository checks.

**Carbon's install-time telemetry:** Carbon's packages (`@carbon/*` and the IBM Plex fonts) run IBM's telemetry,
`@ibm/telemetry-js`, from their `postinstall` scripts. Its README says collection runs on CI servers and in containers,
and that setting the environment variable `IBM_TELEMETRY_DISABLED` to `true` prevents "any and all" data from being
collected. Every install of the page's packages this repository runs sets it: CI's `web` and `e2e` jobs, the
deployment's build of the page, and the commands in `AGENTS.md`, "The page".

### Trust tiers

| Tier | What | Before it is used |
|---|---|---|
| 1, platform | The .NET SDK and Microsoft's packages and container images; GitHub's own actions (`actions/*`) | Pinned. The SDK is the exception: `global.json` names 10.0.405 as the floor and rolls forward to the newest installed patch of the 10.0.4xx band (`latestPatch`) |
| 2, established | Open-source packages, actions and tools with a public repository, a known maintainer, a licence that allows this use, and active releases | Its pull request names why it is needed and its licence; pinned |
| 3, everything else | Anything that does not meet tier 2: a new or single-maintainer project, a fork, a copied script | Its source is read before use; it enters the build only once it meets tier 2 |

The page's npm packages: Microsoft's TypeScript is tier 1. React and its tools are tier 2: React, React Router,
i18next and react-i18next, Carbon React, Vite and its React plugin, Sass, Vitest, jsdom, Testing Library, ESLint and its
plugins, and the React types. Each is named with its licence in the pull request that adds it.

The end-to-end tests' npm packages, in `e2e/`: Microsoft's Playwright (`@playwright/test`, Apache-2.0) and TypeScript
(Apache-2.0) are tier 1; the Node types (`@types/node`, MIT) are tier 2, as the React types are.

**MCP servers, agent skills and editor extensions are held one tier stricter** than their publisher's tier: they run
with the developer's or the agent's access, outside the build and its checks. So:

| Publisher's tier | Its MCP server, skill or extension |
|---|---|
| 1 | Handled as tier 2: the pull request that adds it names why it is used and its licence, and its version is pinned |
| 2 | Handled as tier 3: its source is read and its version pinned, before use |
| 3 | Not used |

**A cloned repository is inspected before it is trusted:** its `.claude/` folder, its `.mcp.json`, and its git hooks
(a hooks folder such as `.githooks/` or `.husky/`, and any `core.hooksPath` it asks for) are read before an agent or a
developer works in it, because each can run commands as soon as the repository is trusted.

### Pinned by hash

NuGet packages, npm packages and GitHub Actions are pinned by hash; the `dotnet-ef` tool is checked by hash on CI
only, named last. How this repository does it:

- **NuGet:** every package's version is exact (`[x.y.z]`) and set once in `Directory.Packages.props`. Each project
  commits its `packages.lock.json`, which records every package in the resolved graph with its content hash. CI
  restores in locked mode (`dotnet restore --locked-mode`), which fails rather than resolve anything the lock files do
  not hold. `nuget.config` takes packages from nuget.org only.
- **GitHub Actions:** each action in `.github/workflows/ci.yml` and `.github/workflows/deploy.yml` is pinned to a full
  commit SHA, its version in a comment. The deploy's page jobs hand the built page from one job to the next with
  GitHub's own `actions/upload-artifact` (v7.0.2) and `actions/download-artifact` (v8.0.2), tier 1, each pinned the
  same way; `ci.yml`'s `e2e` job keeps a failed run's report with the same `actions/upload-artifact`, at the same SHA.
  `Azure/static-web-apps-deploy`, which uploads the page, is pinned by SHA too,
  but it is a container action whose `Dockerfile` starts `FROM mcr.microsoft.com/appsvc/staticappsclient:stable`, a
  moving tag of Microsoft's image (tier 1) that the SHA does not fix. That image is the one unpinned image, accepted:
  the action's SHA cannot pin the image it pulls, and running the image without the action is undocumented.
- **npm:** the page's packages are at exact versions in `src/PpaSettlement.Web/package.json`, and the end-to-end
  tests' in `e2e/package.json`; the `.npmrc` beside each, with `save-exact`, keeps a new one exact. Each has its
  `package-lock.json` committed beside it, which records every package in the resolved graph with its integrity hash.
  CI installs with `npm ci`, which installs what the lock file holds and fails when the lock file and `package.json`
  disagree, rather than update the lock file. The repository's root has no `package.json`.
- **The end-to-end tests' browser:** Chromium, at the build the locked Playwright version names: "Each version of
  Playwright needs specific versions of browser binaries to operate" (Playwright's documentation,
  [Browsers](https://playwright.dev/docs/browsers)). `npx playwright install` downloads it, on CI and on a developer's
  machine; this repository checks no hash of the download.
- **Also pinned:** the SQL Server image, by digest, in `ci.yml`, the integration tests' fixture
  (`Fixtures/SqlServerFixture.cs`) and the end-to-end tests' `e2e/run.ts`; Testcontainers' Ryuk image, by digest, in
  `Fixtures/TestcontainersSetup.cs`; gitleaks, at the version `tools/git-leak-scan/config.json` names, its archive
  checked against its SHA-256 on CI; actionlint v1.7.12, which CI downloads to lint every workflow, its Linux archive
  checked against its SHA-256 in `ci.yml`; the .NET SDK 10.0.405 and ASP.NET Core 10.0.16 images the `Dockerfile`
  builds and runs on, each by the digest of its multi-arch index, its tag beside it.
- **The Bicep CLI:** v0.49.2, which CI downloads to build and lint `infra/` and the deployment downloads to apply it,
  its Linux binary checked against its SHA-256 in `ci.yml` and `deploy.yml`.
- **The `dotnet-ef` tool:** a NuGet package pinned by exact version in `.config/dotnet-tools.json`. A tool manifest
  records no hash, so a local `dotnet tool restore` checks the version only. CI checks the hash: the migrations job
  pins the version and the package's SHA-512 as nuget.org publishes it, fails when the manifest names another
  version, restores the tool into its own empty package folder, and compares the downloaded package with that
  SHA-512 before the tool, extracted from that download, runs. The deployment checks it the same way before it
  builds the migrations bundle.
