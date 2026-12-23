import type { Page } from '@playwright/test';
import { expect, pageText, test, wakeUrl } from '../fixtures.ts';
import { apiOrigin, pageOrigin } from '../run.ts';

// The site's own pages, which show the demo without asking for it: each opens whole while the API cannot be reached,
// and sends no request anywhere but to its own host, save the visit's one read that wakes the database. In both
// languages, 1280 pixels wide and then 360.

type Text = (key: string) => string;

/** Blocks the API, and gives the list of every request the page sends off its own host, as it grows. */
async function blockApi(page: Page): Promise<string[]> {
  const sent: string[] = [];
  page.on('request', (request) => {
    if (new URL(request.url()).origin !== pageOrigin) {
      sent.push(request.url());
    }
  });
  await page.route(`${apiOrigin}/**`, (route) => route.abort());
  return sent;
}

async function expectHome(page: Page, text: Text) {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('home.title'));
  const chart = page.getByRole('slider', { name: text('home.chart.label') });
  await expect(chart).toBeVisible();
  // The figures of noon, typed from the seed's numbers: the sites used 1.2 of the plant's 3.744 kWh.
  await expect(chart).toHaveAttribute(
    'aria-valuetext',
    `12:00, ${text('energy.solarUsed')} 1.200 kWh, ${text('energy.toppedUp')} 0.000 kWh, ${text('run.surplus')} 2.544 kWh`,
  );
  for (const [retailer, tenant] of [
    ['retailer.a', 'tenant-a'],
    ['retailer.b', 'tenant-b'],
  ] as const) {
    const link = page.getByRole('link', { name: `${text('home.retailers.open')} ${text(retailer)}` });
    await expect(link).toBeVisible();
    await expect(link).toHaveAttribute('href', `/t/${tenant}/customers`);
  }
}

async function expectFeatures(page: Page, text: Text) {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('features.title'));
  for (const claim of ['trace', 'terms', 'corrections', 'approval', 'qualified', 'separate']) {
    await expect(page.getByRole('heading', { level: 2, name: text(`features.${claim}.title`) })).toBeVisible();
  }
  // Both retailers' month, typed from the seed's numbers.
  const months = page.getByRole('table', { name: text('features.terms.title') });
  await expect(months.locator('tbody tr').last().getByRole('cell')).toHaveText([
    text('run.surplus'),
    '608.662',
    '657.018',
  ]);
  await expect(page.getByRole('table', { name: text('features.problems.title') }).locator('tbody tr')).toHaveCount(5);
  await expect(page.getByRole('main').getByRole('link', { name: text('shell.openDemo') })).toHaveAttribute(
    'href',
    '/t/tenant-a/customers',
  );
}

async function expectHowItWorks(page: Page, text: Text) {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('how.title'));
  await expect(page.getByRole('heading', { level: 2 })).toHaveCount(6);
  // Site 2's row of the specification's worked half-hour, and the seeded invoice's total, typed by hand.
  const shares = page.getByRole('table', { name: text('how.share.title') });
  await expect(shares.locator('tbody tr').nth(1).getByRole('cell').last()).toHaveText('538');
  const lines = page.getByRole('table', { name: text('how.price.title') });
  await expect(lines.locator('tfoot tr').last().getByRole('cell')).toHaveText(/50,905$/);
  await expect(page.getByRole('slider')).toBeVisible();
  await expect(page.locator('.month-grid__square')).toHaveCount(1440);
}

async function expectAbout(page: Page, text: Text) {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('about.title'));
  await expect(page.getByText(text('about.built.who'))).toBeVisible();
  await expect(page.getByRole('img', { name: text('about.tests.chart') })).toBeVisible();
  for (const part of ['site', 'api', 'database']) {
    await expect(page.getByRole('heading', { level: 3, name: text(`about.runs.${part}`) })).toBeVisible();
  }
}

const pages = [
  { name: 'Home', path: '/', expectPage: expectHome },
  { name: 'Features', path: '/features', expectPage: expectFeatures },
  { name: 'How it works', path: '/how-it-works', expectPage: expectHowItWorks },
  { name: 'About', path: '/about', expectPage: expectAbout },
];

for (const { name, path, expectPage } of pages) {
  test(`${name} is whole with the API out of reach, in both languages and on a phone`, async ({ page, paceApi }) => {
    await paceApi(1); // An aborted read is counted too.
    const sent = await blockApi(page);
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(path);

    for (const language of ['en', 'ja'] as const) {
      await test.step(`${name} in ${language}`, async () => {
        if (language === 'ja') {
          await page.getByRole('tab', { name: '日本語' }).click();
        }
        for (const width of [1280, 360]) {
          await page.setViewportSize({ width, height: 800 });
          await expectPage(page, pageText(language));
          expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(width);
        }
      });
    }

    expect(sent).toEqual([wakeUrl]);
  });
}

test('Features opened from the foot of Home starts at its top', async ({ page, paceApi }) => {
  await paceApi(1);
  await blockApi(page);
  await page.setViewportSize({ width: 1280, height: 800 });
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(pageText('en')('home.title'));
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
  expect(await page.evaluate(() => window.scrollY)).toBeGreaterThan(500);

  // Sent to the link itself: a click by position would first scroll up to the header.
  const link = page.getByRole('banner').getByRole('link', { name: pageText('en')('shell.nav.features') });
  await link.dispatchEvent('click');

  await expect(page.getByRole('heading', { level: 1 })).toHaveText(pageText('en')('features.title'));
  expect(await page.evaluate(() => window.scrollY)).toBe(0);
});
