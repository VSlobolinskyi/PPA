import { expect, pageText, test } from '../fixtures.ts';
import { apiOrigin } from '../run.ts';

const customersUrl = `${apiOrigin}/t/tenant-a/customers`;

// The whole chain once: the built page, its deep link, the API across origins, and the seeded database behind it.
test('Home opens, and tenant-a lists its customers from the API', async ({
  page,
  apiRequests,
  openSite,
  paceApi,
}) => {
  const text = pageText('en');

  // Home shows no data, but sends the visit's one read that wakes the database.
  await openSite('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('home.title'));

  // The screen's first read is fulfilled here and never reaches the API, so the run's count must leave it out. The page waits
  // the second it is told to, then sends the read to the API.
  await page.route(
    customersUrl,
    (route) =>
      route.fulfill({
        status: 503,
        headers: { 'Retry-After': '1', 'Access-Control-Expose-Headers': 'Retry-After' },
      }),
    { times: 1 },
  );
  const fulfilled = page.waitForResponse((response) => response.url() === customersUrl && response.status() === 503);
  const answered = page.waitForResponse((response) => response.url() === customersUrl && response.status() !== 503);
  await paceApi(1);
  const opened = await page.goto('/t/tenant-a/customers');
  expect(opened?.status()).toBe(200);
  await fulfilled;

  const answer = await answered;
  expect(answer.status()).toBe(200);
  const customers = (await answer.json()) as { code: string; name: string }[];
  expect(customers.length).toBeGreaterThan(0);

  const rows = page.getByRole('table', { name: text('customers.title') }).locator('tbody tr');
  await expect(rows).toHaveCount(customers.length);
  for (const [index, { code, name }] of customers.entries()) {
    await expect(rows.nth(index).getByRole('cell')).toHaveText([code, name, text('customers.invoicesLink')]);
  }

  expect((await apiRequests.sent()).map((request) => request.path)).toEqual([
    '/t/tenant-a/customers',
    '/t/tenant-a/customers',
  ]);
});
