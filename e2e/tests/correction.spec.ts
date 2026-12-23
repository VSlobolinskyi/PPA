import { expect, pageText, test } from '../fixtures.ts';
import { apiOrigin } from '../run.ts';

// Tenant A's correction of November 2026 on the seeded chain, reached as a reader does, in each language. Every figure
// is typed by hand from the seed's numbers, never formatted by the page's code. The minus sign is the true one, U+2212,
// and in Japanese the yen sign is the full-width ￥.

const walks = [
  {
    language: 'en',
    yen: '¥',
    sentence:
      "Site 2's solar share fell by 0.250 kWh and the surplus rose by the same amount. The month was settled again and a second invoice replaced the first.",
    breakdown: '¥5 of energy, ¥1 of tax',
    site: 'Site ',
  },
  {
    language: 'ja',
    yen: '￥',
    sentence:
      '事業所2へのPPA供給分が0.250 kWh減り、同じ量だけ余剰電力量が増えました。対象月の精算をやり直し、2通目の請求書を発行して1通目と差し替えました。',
    breakdown: '電気料金 ￥5、消費税 ￥1',
    site: '事業所',
  },
] as const;

const customersPath = '/t/tenant-a/customers';

for (const { language, yen, sentence, breakdown, site } of walks) {
  test(`tenant-a's correction in ${language}, from its month to the two invoices side by side`, async ({
    page,
    apiRequests,
    paceApi,
  }) => {
    test.setTimeout(90_000);
    const text = pageText(language);

    const statuses: number[] = [];
    page.on('response', (response) => {
      if (response.url().startsWith(`${apiOrigin}/t/`)) {
        statuses.push(response.status());
      }
    });

    /** Does `action`, which makes the page send `count` reads, and waits until each has answered. */
    const reading = async (count: number, action: () => Promise<unknown>) => {
      await paceApi(count);
      const before = (await apiRequests.sent()).length;
      await action();
      await expect.poll(async () => (await apiRequests.sent()).length - before).toBe(count);
    };

    await reading(1, () => page.goto(customersPath));
    if (language === 'ja') {
      await page.getByRole('tab', { name: '日本語' }).click();
    }
    await reading(2, () => page.getByRole('link', { name: text('customers.invoicesLink') }).click());
    await reading(5, () => page.getByRole('link', { name: text('correction.fromMonth') }).click());

    await expect(page).toHaveURL(/\/t\/tenant-a\/customers\/[0-9a-f-]{36}\/correction\?month=2026-11$/);
    await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('correction.title'));
    await expect(page.getByText(sentence, { exact: true })).toBeVisible();
    await expect(page.locator('.correction__total')).toHaveText([`${yen}50,911`, `${yen}50,905`, `\u2212${yen}6`]);
    await expect(page.getByText(breakdown, { exact: true })).toBeVisible();

    const table = page.getByRole('table', { name: text('correction.title') });
    const solar = text('line.solar');
    const topUp = text('line.topUp');
    const lines = [
      [`${site}1`, solar, '295.730', '5,441', '295.730', '5,441', ''],
      [`${site}1`, topUp, '359.470', '8,932', '359.470', '8,932', ''],
      [`${site}2`, solar, '490.073', '9,017', '489.823', '9,012', '5'],
      [`${site}2`, topUp, '597.127', '14,838', '597.127', '14,838', ''],
      [`${site}3`, solar, '165.785', '3,050', '165.785', '3,050', ''],
      [`${site}3`, topUp, '201.415', '5,005', '201.415', '5,005', ''],
    ] as const;
    const rows = table.locator('tbody tr');
    await expect(rows).toHaveCount(lines.length);
    for (const [index, [name, line, before, beforeYen, after, afterYen, fell]] of lines.entries()) {
      await expect(rows.nth(index).getByRole('cell')).toHaveText([
        name,
        line,
        before,
        yen + beforeYen,
        after,
        yen + afterYen,
        fell ? `\u2212${yen}${fell}` : '–',
      ]);
    }
    await expect(table.locator('tfoot tr').nth(0).getByRole('cell')).toHaveText([
      `${yen}4,628`,
      '',
      `${yen}4,627`,
      `\u2212${yen}1`,
    ]);
    await expect(table.locator('tfoot tr').nth(1).getByRole('cell')).toHaveText([
      `${yen}50,911`,
      '',
      `${yen}50,905`,
      `\u2212${yen}6`,
    ]);
    // The changed rows, and no other, have a bar at their edge.
    const marked = await table.locator('tbody tr, tfoot tr').evaluateAll((all) =>
      all.map((row) => getComputedStyle(row.firstElementChild!).borderInlineStartWidth !== '0px'),
    );
    expect(marked).toEqual([false, false, true, false, false, false, true, false]);

    // On a phone the table scrolls in its own box, the page does not, and nothing is read again.
    await page.setViewportSize({ width: 360, height: 800 });
    const box = page.locator('.cds--data-table-content', { has: table });
    expect(await box.evaluate((e) => e.scrollWidth > e.clientWidth)).toBe(true);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(360);
    expect(await apiRequests.sent()).toHaveLength(8);
    expect(statuses).toEqual(Array(8).fill(200));
  });
}
