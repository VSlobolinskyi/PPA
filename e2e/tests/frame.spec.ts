import type { Page, Response } from '@playwright/test';
import { expect, pageText, test } from '../fixtures.ts';
import { apiOrigin, pageOrigin } from '../run.ts';

// The page's frame: Home, a tenant's customers, the language and theme switches, and what a screen shows while a
// read waits, finds nothing or fails. Every expected text is read from the page's own payloads, and every expected row
// from the page's own response, never by a second request.

const en = pageText('en');
const ja = pageText('ja');
const tenants = ['tenant-a', 'tenant-b'];

const customersUrl = (tenant: string) => `${apiOrigin}/t/${tenant}/customers`;

/** The page's next response of `status` to its read of the tenant's customers. */
const customersAnswer = (page: Page, tenant: string, status: number) =>
  page.waitForResponse((response) => response.url() === customersUrl(tenant) && response.status() === status);

/** Asserts that the screen lists exactly the customers `answer` holds, in its order, each with its invoices' link. */
async function expectCustomers(page: Page, answer: Response) {
  const customers = (await answer.json()) as { code: string; name: string }[];
  expect(customers.length).toBeGreaterThan(0);
  const rows = page.getByRole('table', { name: en('customers.title') }).locator('tbody tr');
  await expect(rows).toHaveCount(customers.length);
  for (const [index, { code, name }] of customers.entries()) {
    await expect(rows.nth(index).getByRole('cell')).toHaveText([code, name, en('customers.invoicesLink')]);
  }
}

/**
 * Answers the page's next read of tenant-a's customers with `status`, here and not from the API. The read after it is
 * held until the function returned is called, so the screen in between can be read at leisure, then goes on to the
 * API. The headers are the API's own for a wait: a `Retry-After` the page may read across origins.
 */
async function answerOnce(page: Page, status: number): Promise<() => void> {
  let answered = false;
  let release = () => {};
  const released = new Promise<void>((resolve) => (release = resolve));
  await page.route(customersUrl('tenant-a'), async (route) => {
    if (answered) {
      await released;
      await route.continue();
      return;
    }
    answered = true;
    await route.fulfill({
      status,
      headers: { 'Retry-After': '1', 'Access-Control-Expose-Headers': 'Retry-After' },
    });
  });
  return release;
}

/** Asserts Home in the language of `text`: the product's name, the title, and the way to each retailer's data. */
async function expectHome(page: Page, text: (key: string) => string) {
  await expect(page.getByRole('banner', { name: 'PPA settlement' })).toBeVisible();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('home.title'));
  for (const retailer of ['retailer.a', 'retailer.b']) {
    const link = page.getByRole('link', { name: `${text('home.retailers.open')} ${text(retailer)}` });
    await expect(link).toBeVisible();
  }
}

const chooseJapanese = (page: Page) => page.getByRole('tab', { name: '日本語' }).click();

test('Home shows the product and both retailers, in English and in Japanese', async ({ page, openSite }) => {
  await openSite('/');
  await expectHome(page, en);
  await expect(page.locator('html')).toHaveAttribute('lang', 'en');

  await chooseJapanese(page);
  await expectHome(page, ja);
  await expect(page.locator('html')).toHaveAttribute('lang', 'ja');
});

test('the language chosen holds across a reload', async ({ page, openSite }) => {
  await openSite('/');
  await chooseJapanese(page);
  await expectHome(page, ja);

  await page.reload();
  await expectHome(page, ja);
});

/** The ground of each theme, as Carbon sets it. */
const grounds = { light: 'rgb(255, 255, 255)', dark: 'rgb(22, 22, 22)' };

/** Asserts the theme on screen: the page's own ground, and the scheme the browser's scroll bars follow. */
async function expectTheme(page: Page, theme: 'light' | 'dark') {
  await expect(page.locator('.page')).toHaveCSS('background-color', grounds[theme]);
  await expect(page.locator('html')).toHaveCSS('color-scheme', theme);
}

test('the theme is the system’s until the reader presses the switch, whose choice holds across a reload', async ({
  page,
  openSite,
}) => {
  await page.emulateMedia({ colorScheme: 'dark' });
  await openSite('/');
  await expectTheme(page, 'dark');
  await page.emulateMedia({ colorScheme: 'light' });
  await expectTheme(page, 'light');

  await page.getByRole('button', { name: en('shell.theme.toDark') }).click();
  await expectTheme(page, 'dark');

  await page.reload();
  await expectTheme(page, 'dark');
  await expect(page.getByRole('button', { name: en('shell.theme.toLight') })).toBeVisible();
});

for (const tenant of tenants) {
  test(`${tenant}'s customers are the ones the API answers`, async ({ page, paceApi }) => {
    await paceApi(1);
    const answer = customersAnswer(page, tenant, 200);
    await page.goto(`/t/${tenant}/customers`);
    await expectCustomers(page, await answer);
  });
}

test('on a phone the pages fold into a menu, which Escape closes and a followed link too', async ({ page, openSite }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await openSite('/');
  const banner = page.getByRole('banner');
  const about = banner.getByRole('link', { name: en('shell.nav.about') });
  const menu = banner.getByRole('button', { name: en('shell.menu.open') });
  await expect(about).toBeHidden();

  await menu.click();
  await expect(about).toBeVisible();
  await expect(banner.getByRole('link', { name: en('shell.nav.home') })).toHaveAttribute('aria-current', 'page');
  await page.keyboard.press('Escape');
  await expect(about).toBeHidden();
  await expect(menu).toBeFocused();

  await menu.click();
  await about.click();
  await expect(page).toHaveURL('/about');
  await expect(about).toBeHidden();

  await page.setViewportSize({ width: 1280, height: 800 });
  await expect(about).toHaveAttribute('aria-current', 'page');
  await expect(menu).toBeHidden();
});

test('an unknown path shows not found', async ({ page }) => {
  await page.goto('/no-such-page');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(en('notFound.title'));
  await expect(page.getByText(en('notFound.body'))).toBeVisible();
});

test('an unknown tenant shows not found', async ({ page, paceApi }) => {
  await paceApi(1);
  const answer = customersAnswer(page, 'no-such-tenant', 404);
  await page.goto('/t/no-such-tenant/customers');
  await answer;
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(en('notFound.title'));
  await expect(page.getByText(en('notFound.body'))).toBeVisible();
});

for (const { status, title, waiting } of [
  { status: 503, title: 'state.waking.title', waiting: 'state.waking.retrying' },
  { status: 429, title: 'state.limited.title', waiting: 'state.limited.waiting' },
]) {
  test(`a ${status} shows its wait, then the customers`, async ({ page, paceApi }) => {
    await paceApi(1);
    const release = await answerOnce(page, status);
    const answer = customersAnswer(page, 'tenant-a', 200);
    await page.goto('/t/tenant-a/customers');
    await expect(page.getByText(en(title))).toBeVisible();
    await expect(page.getByText(en(waiting))).toBeVisible();

    release();
    await expectCustomers(page, await answer);
    await expect(page.getByText(en(title))).toBeHidden();
  });
}

test('an error offers a retry, which reaches the API', async ({ page, paceApi }) => {
  await paceApi(1);
  const release = await answerOnce(page, 500);
  release();
  await page.goto('/t/tenant-a/customers');
  await expect(page.getByRole('alert')).toContainText(en('state.error.title'));

  const answer = customersAnswer(page, 'tenant-a', 200);
  await page.getByRole('button', { name: en('state.error.retry') }).click();
  await expectCustomers(page, await answer);
  await expect(page.getByRole('alert')).toBeHidden();
});

test('the page reads the API across origins', async ({ page, paceApi }) => {
  await paceApi(1);
  const answer = customersAnswer(page, 'tenant-a', 200);
  await page.goto('/t/tenant-a/customers');
  const response = await answer;
  expect((await response.request().allHeaders())['origin']).toBe(pageOrigin);
  expect(response.headers()['access-control-allow-origin']).toBe(pageOrigin);
});
