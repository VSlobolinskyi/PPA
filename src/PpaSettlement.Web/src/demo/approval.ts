/**
 * When the demo month's current invoice was approved, in UTC. The seed job stamps it anew in every database, so the
 * demo month's file leaves it out and the page holds the live demo's: `approval.approvedAtUtc` of `tenant-a`'s current
 * invoice, `tenant-a-202611-C01-2`, as the public API's `GET /t/tenant-a/invoices/{id}` answered it on 2026-12-23. A
 * reader who opens that invoice in the demo sees the same time. A new database in production changes it: read it again.
 */
export const approvedAtUtc = '2026-12-19T14:05:47.8963498Z';
