import type { Page } from '@playwright/test';
import { expect, pageText, test } from '../fixtures.ts';

// The ways from the site's own pages into the demo: How it works leads to the invoice it has worked out.

const heading = (page: Page) => page.getByRole('heading', { level: 1 });

test('"Open this invoice" ends on the invoice How it works adds up to, and Back returns to its place', async ({
  page,
  apiRequests,
  paceApi,
}) => {
  const text = pageText('en');
  // The month's invoices and the invoice, after the one read a visit may send to wake the database.
  await paceApi(3);
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/how-it-works');
  const lines = page.getByRole('table', { name: text('how.price.title') });
  await expect(lines.locator('tfoot tr').last().getByRole('cell')).toHaveText('¥50,905');

  await page.getByRole('link', { name: text('how.approve.open') }).click();

  await expect(page).toHaveURL(/\/t\/tenant-a\/invoices\/[0-9a-f-]{36}$/);
  await expect(page.getByText('tenant-a-202611-C01-2', { exact: true }).first()).toBeVisible();
  await expect(page.locator('.invoice__due')).toContainText('¥50,905');
  const invoice = new URL(page.url()).pathname;
  const reads = (await apiRequests.sent()).map(({ path }) => path).filter((path) => path !== '/t/tenant-a/customers');
  expect(reads).toEqual([expect.stringMatching(/^\/t\/tenant-a\/customers\/[0-9a-f-]{36}\/invoices$/), invoice]);

  await page.goBack();
  await expect(page).toHaveURL('/how-it-works');
  await expect(page.getByRole('link', { name: text('how.approve.open') })).toBeInViewport();
  await expect(heading(page)).not.toBeInViewport();
});
