import type { Key } from '../i18n/keys';

/**
 * What the parts of a path must look like, and the paths the screens link to and read. A part that fails its check
 * names nothing the API could know, so the screen shows not found and sends no request.
 */

/** Whether a path segment can be a tenant's key: letters, digits, `-` and `_`. */
export function isTenantKey(value: string): boolean {
  return /^[A-Za-z0-9_-]+$/.test(value);
}

/** Whether a path segment is a GUID, as the API writes a record's id. */
export function isGuid(value: string): boolean {
  return /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(value);
}

/** Whether a value is a billing month written `yyyy-MM`, in the years the API takes: 0001 to 9999. */
export function isBillingMonth(value: string): boolean {
  return /^\d{4}-(0[1-9]|1[0-2])$/.test(value) && !value.startsWith('0000');
}

/** The billing month `step` months after `month`, both written `yyyy-MM`. */
export function stepMonth(month: string, step: number): string {
  const [year = 0, monthOfYear = 0] = month.split('-').map(Number);
  const months = year * 12 + (monthOfYear - 1) + step;
  const pad = (value: number, length: number) => String(value).padStart(length, '0');
  return `${pad(Math.floor(months / 12), 4)}-${pad((months % 12) + 1, 2)}`;
}

/** A tenant's customers. */
export function customersPath(tenant: string): string {
  return `/t/${tenant}/customers`;
}

/** Where the demo opens: the first retailer's customers. */
export const demoPath = customersPath('tenant-a');

/** The site's own pages, in the header's order. */
export const sitePages: readonly { path: string; name: Key }[] = [
  { path: '/', name: 'shell.nav.home' },
  { path: '/features', name: 'shell.nav.features' },
  { path: '/how-it-works', name: 'shell.nav.how' },
  { path: '/about', name: 'shell.nav.about' },
];

/** A customer's invoices of one billing month. The API's own route reads the same, so this is also the read's path. */
export function monthInvoicesPath(tenant: string, customerId: string, month: string): string {
  return `/t/${tenant}/customers/${customerId}/invoices?month=${month}`;
}

/**
 * The way to a customer's current invoice of a month, for a link that does not know its id. A screen of the page's own,
 * which goes on to the invoice: the API has no such route.
 */
export function currentInvoicePath(tenant: string, customerId: string, month: string): string {
  return `/t/${tenant}/customers/${customerId}/current-invoice?month=${month}`;
}

/** What the correction of a customer's billing month changed. A screen of the page's own: the API has no such route. */
export function correctionPath(tenant: string, customerId: string, month: string): string {
  return `/t/${tenant}/customers/${customerId}/correction?month=${month}`;
}

/** One invoice. The API's own route reads the same, so this is also the read's path. */
export function invoicePath(tenant: string, invoiceId: string): string {
  return `/t/${tenant}/invoices/${invoiceId}`;
}

/** One settlement run. The API's own route reads the same, so this is also the read's path. */
export function runPath(tenant: string, runId: string): string {
  return `/t/${tenant}/runs/${runId}`;
}
