# How changes land

This repository is written by AI coding agents (Claude) under the owner's direction, and reviewed by an AI review
that did not write the change. Commits carry a `Co-Authored-By` trailer naming the agent.

## Branches

| Branch        | Role                  | Receives                                                        | Deploys          |
| ------------- | --------------------- | --------------------------------------------------------------- | ---------------- |
| `main`        | production            | release pull requests from `integration`; hotfix pull requests  | to production    |
| `integration` | the release candidate | promotion pull requests from `development`; back-merges from `main` | nothing; runs the release check |
| `development` | day-to-day work       | work pull requests; back-merges from `main`                     | nothing          |

Nothing is committed directly to these three; every change reaches them by pull request.

Work branches start from `development` and are named `<type>/<short-slug>`, for example
`feat/largest-remainder-allocation`; the types are those of the pull request title below. A hotfix starts from `main`
as `hotfix/<short-slug>`.

## Pull requests

- **Title:** [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/), `type(scope): summary` in the
  imperative, at most 72 characters. Types: `feat`, `fix`, `refactor`, `perf`, `test`, `docs`, `build`, `ci`,
  `chore`. Scopes: `domain`, `api`, `data`, `web`, `infra`, `ci`, `docs`, `release`. A breaking change adds `!` after
  the scope and says what breaks in the body. Promotions use the fixed form `release: <version>`, shown below.
- **Body:** the template's sections: what and why, the `SPEC.md` rules it implements or changes (by id), how it was
  tested, and the risk and the way back.
- **Size:** one concern per pull request.
- **Labels:** one `type:` and one or more `area:` labels, matching the title; `breaking` where it applies.

### How each kind merges

| Pull request                              | Title                              | Merge method  | Then                                                |
| ----------------------------------------- | ---------------------------------- | ------------- | --------------------------------------------------- |
| work branch → `development`               | `type(scope): summary`             | squash        | the work branch is deleted (`--delete-branch`)      |
| `development` → `integration`             | `release: vX.Y.Z-rc.N`             | merge commit  | tag `vX.Y.Z-rc.N` on `integration`                  |
| `integration` → `main`                    | `release: vX.Y.Z`                  | merge commit  | tag `vX.Y.Z` on `main`, GitHub release              |
| `hotfix/*` → `main`                       | `fix(scope): summary`              | squash        | the branch is deleted (`--delete-branch`); tag the next patch version on `main`, GitHub release |
| `main` → `integration`, `main` → `development` | `chore(release): back-merge vX.Y.Z` | merge commit | made right after a hotfix's tag                     |

Promotions and back-merges are never squashed or rebased, so each branch's history is contained in the next one's. A
promotion's body lists the pull requests it carries; it does not use the template. Merges are made with
`gh pr merge`, giving the subject (the title) and a body that ends with the agent's `Co-Authored-By` trailer, so the
commits GitHub writes carry it too. A work or hotfix merge also passes `--delete-branch`, which deletes its branch; a
promotion or a back-merge never does. The repository's automatic deletion of head branches is off, because with no
branch rules it would delete `development` when a promotion from it merges. A back-merge with conflicts goes through
a branch `chore/back-merge-vX.Y.Z` made from `main`, with the target merged into it and resolved there, so nothing is
committed to `main` itself; it merges as a merge commit, like any back-merge, never squashed.

### What a merge needs

1. The checks pass: build, format, tests (unit, property, integration) and the leak scan.
2. On work and hotfix pull requests: an independent review passes. An AI reviewer that did not write the change
   judges it against its request and the `SPEC.md` rules it cites. A failing review is fixed on the same branch and
   reviewed again on the new commits.
3. On promotions to `integration` and `main`: no commit of `main` other than a merge commit is missing from the head
   (a CI check: `git rev-list --no-merges origin/main ^HEAD` is empty). A hotfix is a squashed commit, so a missed
   back-merge stops the promotion; release merge commits are ignored. `HEAD` is the pull request's head commit
   (`github.event.pull_request.head.sha`), not GitHub's merge ref, and the job fetches `main` in full.
4. On a promotion to `main`: the release check on `integration` passes: every suite on the exact commit, and the
   migrations applied to a scratch database.

## Versions

[Semantic Versioning](https://semver.org/spec/v2.0.0.html), `0.y.z` until the service is feature-complete against
`SPEC.md`.

- **Choosing the version:** since the previous release, any `feat` or breaking change raises the minor version while
  the major is 0 (from 1.0.0, a breaking change raises the major); otherwise `fix`, `perf` or `refactor` raise the
  patch. `docs`, `test`, `ci`, `build` and `chore` alone make no release.
- **Release candidates:** the version is fixed when the first promotion of that release opens, as `rc.1`; each later
  promotion of the same version raises N by one; a new version starts again at `rc.1`. A later promotion that carries
  a change raising the version further starts that new version at `rc.1`. Any promotion after the first updates the
  changelog entry first, through a `chore(release)` work pull request.
- **Changelog:** before the first promotion of a version, a work pull request `chore(release): prepare vX.Y.Z` adds
  its entry to `CHANGELOG.md` on `development`: the work pull request titles since the previous release, grouped by
  type, promotions and back-merges left out. A hotfix adds its own entry in its pull request.
- **Tags:** annotated (`git tag -a`), created and pushed first; the GitHub release is then made on that tag
  (`gh release create <tag> --verify-tag`), its notes the changelog entry.
