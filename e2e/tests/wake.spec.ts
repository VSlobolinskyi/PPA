import type { Page } from '@playwright/test';
import { expect, pageText, test, wakeUrl } from '../fixtures.ts';

// The notice while the database wakes. The database here is always awake, so the visit's first read is answered 503 by
// the test, with the headers the API sends; the read after it is held until the test lets it go on to the API.

/** Puts the database to sleep for the page, and gives what wakes it. */
async function putDatabaseToSleep(page: Page): Promise<() => void> {
  let asleep = true;
  let wake = () => {};
  const woken = new Promise<void>((resolve) => (wake = resolve));
  await page.route(wakeUrl, async (route) => {
    if (asleep) {
      asleep = false;
      await route.fulfill({
        status: 503,
        headers: { 'Retry-After': '1', 'Access-Control-Expose-Headers': 'Retry-After' },
      });
      return;
    }
    await woken;
    await route.continue();
  });
  return wake;
}

const en = pageText('en');

test('a visit wakes the database once, and is told so from page to page until the demo is ready', async ({
  page,
  apiRequests,
  paceApi,
}) => {
  await paceApi(1);
  const wake = await putDatabaseToSleep(page);
  const notice = page.getByRole('status');
  await page.goto('/');
  await expect(notice).toHaveText(en('wake.waking.title') + en('wake.waking.body'));

  await page.getByRole('banner').getByRole('link', { name: en('shell.nav.features') }).click();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(en('features.title'));
  await expect(notice).toHaveText(en('wake.waking.title') + en('wake.waking.body'));

  wake();
  await expect(notice).toHaveText(en('wake.ready.title'));

  // A reload neither sends the read again nor shows the notice.
  await page.reload();
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(en('features.title'));
  await expect(notice).toBeEmpty();
  expect(await apiRequests.sent()).toHaveLength(1);
});

for (const language of ['en', 'ja'] as const) {
  test(`the notice in ${language} leaves Home's buttons free, and the rest scrolls clear of it`, async ({
    page,
    paceApi,
  }) => {
    const text = pageText(language);
    await paceApi(1); // The read sent again may be counted, though it is held.
    await putDatabaseToSleep(page);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto('/');
    if (language === 'ja') {
      await page.getByRole('tab', { name: '日本語' }).click();
    }
    const card = page.locator('.wake');
    await expect(card).toContainText(text('wake.waking.title'));

    /** Where the card's top is, and an element's bottom, in the window. */
    const top = async () => (await card.boundingBox())!.y;
    for (const button of ['shell.openDemo', 'home.seeHow']) {
      const box = (await page.getByRole('main').getByRole('link', { name: text(button) }).boundingBox())!;
      expect(box.y + box.height).toBeLessThanOrEqual(await top());
    }

    await page.setViewportSize({ width: 360, height: 800 });

    // The keyboard, down the whole page: each control it reaches is above the card, until it reaches the card's own.
    const close = card.getByRole('button', { name: text('wake.close') });
    let reached = 0;
    for (; reached < 40; reached++) {
      await page.keyboard.press('Tab');
      if (await close.evaluate((e) => e === document.activeElement)) {
        break;
      }
      const bottom = await page.evaluate(() => document.activeElement!.getBoundingClientRect().bottom);
      expect(bottom, `control ${reached + 1}`).toBeLessThanOrEqual(await top());
    }
    expect(reached).toBeGreaterThan(5);
    expect(reached).toBeLessThan(40);

    // At the page's end the footer's last line is above the card.
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
    const footer = (await page.getByRole('contentinfo').boundingBox())!;
    expect(footer.y + footer.height).toBeLessThanOrEqual(await top());

    await close.click();
    await expect(close).toBeHidden();
  });
}
