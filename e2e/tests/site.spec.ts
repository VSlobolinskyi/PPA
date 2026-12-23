import type { Page } from '@playwright/test';
import { expect, pageText, test } from '../fixtures.ts';

// The ways between the site's own pages and into the demo, by the header, and How it works' way to its invoice.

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

const sitePages = {
  home: { path: '/', title: 'home.title' },
  features: { path: '/features', title: 'features.title' },
  how: { path: '/how-it-works', title: 'how.title' },
  about: { path: '/about', title: 'about.title' },
} as const;

type SitePage = keyof typeof sitePages;

/** A walk from Home and back to it that takes each page's way to each of the other three once: 12 steps. */
const walk: SitePage[] = [
  'features',
  'home',
  'how',
  'home',
  'about',
  'features',
  'how',
  'features',
  'about',
  'how',
  'about',
  'home',
];

for (const { language, width, menu } of [
  { language: 'en', width: 1280, menu: false },
  { language: 'ja', width: 390, menu: true },
] as const) {
  test(`the header of each page opens the other three and the demo, in ${language} at ${width} pixels`, async ({
    page,
    apiRequests,
    paceApi,
  }) => {
    const text = pageText(language);
    const banner = page.getByRole('banner');
    /** Follows a link of the header, from its menu where the screen is narrow. */
    const follow = async (name: string) => {
      if (menu) {
        await banner.getByRole('button', { name: text('shell.menu.open') }).click();
      }
      await banner.getByRole('link', { name, exact: true }).click();
    };

    // The demo opened from each page is one read, four in all, after the one a visit may send to wake the database.
    await paceApi(5);
    await page.setViewportSize({ width, height: 844 });
    await page.goto('/');
    if (language === 'ja') {
      await page.getByRole('tab', { name: '日本語' }).click();
    }

    const left = new Set<SitePage>();
    let opened = 0;
    let from: SitePage = 'home';
    for (const to of walk) {
      if (!left.has(from)) {
        left.add(from);
        await follow(text('shell.openDemo'));
        await expect(page).toHaveURL('/t/tenant-a/customers');
        await expect(page.getByRole('link', { name: text('customers.invoicesLink') }).first()).toBeVisible();
        opened += 1;
        await page.goBack();
        await expect(heading(page)).toHaveText(text(sitePages[from].title));
      }
      await follow(text(`shell.nav.${to}`));
      await expect(page).toHaveURL(sitePages[to].path);
      await expect(heading(page)).toHaveText(text(sitePages[to].title));
      from = to;
    }

    expect(opened).toBe(4);
    const reads = (await apiRequests.sent()).map(({ path }) => path);
    expect(new Set(reads)).toEqual(new Set(['/t/tenant-a/customers']));
    expect(reads.length).toBeGreaterThanOrEqual(4);
    expect(reads.length).toBeLessThanOrEqual(5);
  });
}
