/**
 * The counts About shows, all read at one release, whose version the page names beside them. The tests' are the passes
 * that release's CI run reports: the service's by kind from the `test` job, whose anchor, isolation, model-conformance
 * and pinned-run kinds are taken together, the page's from `web`, and the browser's from `e2e`. The rules are SPEC.md's.
 */
export const counts = {
  version: 'v1.1.0',
  service: {
    integration: 207,
    unit: 79,
    generated: 19,
    worked: 10,
  },
  page: 404,
  browser: 28,
  rules: 29,
};
