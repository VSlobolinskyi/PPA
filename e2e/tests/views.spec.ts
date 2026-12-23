import { mkdirSync } from 'node:fs';
import path from 'node:path';
import type { Page } from '@playwright/test';
import { expect, pageText, test } from '../fixtures.ts';
import { apiOrigin, outputFolder } from '../run.ts';

// The views on the seeded chain, walked as a reader does: a tenant's customers, a customer's invoices of November
// 2026, the correction, the run behind it, and back. Each id, name, number, status and time expected is read from the
// page's own responses. Each energy and yen figure is typed by hand from the seed's numbers, never formatted by the
// page's code. Each view is checked and photographed at 1280 pixels wide, then narrowed to 360 with no new read.

type Language = 'en' | 'ja';

interface Customer {
  id: string;
  code: string;
  name: string;
}

interface MonthInvoice {
  id: string;
  number: string;
  status: 'issued' | 'superseded';
  issueDate: string;
  correctsInvoiceId: string | null;
  settlementRunId: string;
}

interface Invoice extends MonthInvoice {
  approval: { approvedBy: string; approvedAtUtc: string };
  seller: { legalName: string; registrationNumber: string };
  buyer: { name: string };
  lines: { siteCode: string; kind: 'Ppa' | 'TopUp'; description: string }[];
}

interface Run {
  createdAtUtc: string;
  sites: { code: string }[];
}

interface Walk {
  language: Language;
  tenant: string;
  /** The first invoice's total, then its correction's. */
  totals: [string, string];
  /** The correction's lines, by site, the PPA share before the top-up: energy in kWh, price for one kWh, amount. */
  lines: [string, string, string][];
  taxable: string;
  tax: string;
  /** The correction's run, in kWh. The allocated figure is the sum of the three sites' PPA shares. */
  generation: string;
  allocated: string;
  surplus: string;
  /** By site: consumption, PPA share, top-up. */
  sites: [string, string, string][];
}

const walks: Walk[] = [
  {
    language: 'en',
    tenant: 'tenant-a',
    totals: ['¥50,911', '¥50,905'],
    lines: [
      ['295.730', '¥18.40', '¥5,441'],
      ['359.470', '¥24.85', '¥8,932'],
      ['489.823', '¥18.40', '¥9,012'],
      ['597.127', '¥24.85', '¥14,838'],
      ['165.785', '¥18.40', '¥3,050'],
      ['201.415', '¥24.85', '¥5,005'],
    ],
    taxable: '¥46,278',
    tax: '¥4,627',
    generation: '1,560.000',
    allocated: '951.338', // 295.730 + 489.823 + 165.785
    surplus: '608.662',
    sites: [
      ['655.200', '295.730', '359.470'],
      ['1,086.950', '489.823', '597.127'],
      ['367.200', '165.785', '201.415'],
    ],
  },
  {
    // In Japanese the yen sign is the full-width ￥.
    language: 'ja',
    tenant: 'tenant-b',
    totals: ['￥51,254', '￥51,250'],
    lines: [
      ['313.373', '￥18.40', '￥5,766'],
      ['341.827', '￥24.85', '￥8,494'],
      ['420.604', '￥18.40', '￥7,739'],
      ['666.346', '￥24.85', '￥16,558'],
      ['169.005', '￥18.40', '￥3,109'],
      ['198.195', '￥24.85', '￥4,925'],
    ],
    taxable: '￥46,591',
    tax: '￥4,659',
    generation: '1,560.000',
    allocated: '902.982', // 313.373 + 420.604 + 169.005
    surplus: '657.018',
    sites: [
      ['655.200', '313.373', '341.827'],
      ['1,086.950', '420.604', '666.346'],
      ['367.200', '169.005', '198.195'],
    ],
  },
];

/** How each language writes the chain's months, the billing period, a date, and a UTC instant's time in Japan. */
const written = {
  en: {
    november: 'November 2026',
    october: 'October 2026',
    period: 'November 1 – 30, 2026',
    date: (date: string) => {
      const [year, month, day] = date.split('-').map(Number);
      return `${englishMonths[month! - 1]} ${day}, ${year}`;
    },
    jstTime: (instant: string) => `${written.en.date(inJapan(instant).date)} at ${inJapan(instant).time}`,
  },
  ja: {
    november: '2026年11月',
    october: '2026年10月',
    period: '2026年11月1日～2026年11月30日',
    date: (date: string) => {
      const [year, month, day] = date.split('-').map(Number);
      return `${year}年${month}月${day}日`;
    },
    jstTime: (instant: string) => `${written.ja.date(inJapan(instant).date)} ${inJapan(instant).time}`,
  },
};

const englishMonths = [
  ...['January', 'February', 'March', 'April', 'May', 'June'],
  ...['July', 'August', 'September', 'October', 'November', 'December'],
];

/** A UTC instant's date and minute in Japan, nine hours ahead all year. */
function inJapan(instant: string): { date: string; time: string } {
  const local = new Date(Date.parse(instant) + 9 * 60 * 60 * 1000).toISOString();
  return { date: local.slice(0, 10), time: local.slice(11, 16) };
}

const wide = { width: 1280, height: 800 };
const narrow = { width: 360, height: 800 };

/** Saves the whole view as `<view>-<language>-<width>.png` in the run's output. */
async function photograph(page: Page, view: string, language: Language, width: number) {
  await page.evaluate(() => document.fonts.ready);
  const folder = path.join(outputFolder, 'screenshots');
  mkdirSync(folder, { recursive: true });
  await page.screenshot({ path: path.join(folder, `${view}-${language}-${width}.png`), fullPage: true });
}

for (const walk of walks) {
  const { language, tenant } = walk;
  const words = written[language];
  const texts = pageText(language);
  /** The page's text for `key`, each `{{name}}` in it replaced by its value. */
  const text = (key: string, values: Record<string, string> = {}) =>
    texts(key).replace(/\{\{(\w+)\}\}/g, (_, name: string) => values[name] ?? `{{${name}}}`);

  test(`${tenant}'s chain in ${language}, from its customers to a run and back`, async ({
    page,
    apiRequests,
    openSite,
    paceApi,
  }) => {
    // Two languages' walks share the run's request limit, so the second may wait for its share, step by step.
    test.setTimeout(90_000);
    await page.setViewportSize(wide);

    /** Does `action`, which makes the page read each of `paths` once, and gives the answers' bodies. */
    const reading = async (paths: string[], action: () => Promise<unknown>): Promise<unknown[]> => {
      await paceApi(paths.length);
      const answers = paths.map((read) => page.waitForResponse((response) => response.url() === apiOrigin + read));
      await action();
      return Promise.all(
        answers.map(async (answer) => {
          const response = await answer;
          expect(response.status()).toBe(200);
          return response.json();
        }),
      );
    };

    /** The view at both widths: photographed, then narrowed, where it must not scroll sideways nor read again. */
    const atBothWidths = async (view: string, scrollingTable?: string) => {
      await photograph(page, view, language, wide.width);
      await test.step(`${view} in ${language}, 360 pixels wide`, async () => {
        const before = await apiRequests.sent();
        await page.setViewportSize(narrow);
        await photograph(page, view, language, narrow.width);
        expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(narrow.width);
        if (scrollingTable !== undefined) {
          const table = page.getByRole('table', { name: scrollingTable });
          const box = page.locator('.cds--data-table-content', { has: table });
          const { inside, shown } = await box.evaluate((e) => ({ inside: e.scrollWidth, shown: e.clientWidth }));
          expect(inside).toBeGreaterThan(shown);
        }
        expect(await apiRequests.sent()).toEqual(before);
        await page.setViewportSize(wide);
      });
    };

    const rowsOf = (table: string) => page.getByRole('table', { name: table, exact: true }).locator('tbody tr');
    /** The value beside `label` in a list of facts. */
    const fact = (label: string) =>
      page.locator('dt').getByText(label, { exact: true }).locator('xpath=following-sibling::dd[1]');

    const customersPath = `/t/${tenant}/customers`;
    let customer!: Customer;
    let invoices!: MonthInvoice[];
    let invoice!: Invoice;

    /** The month's list: both invoices, the first struck out and superseded by the second. */
    const expectNovember = async () => {
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(customer.name);
      await expect(page.getByText(words.november, { exact: true })).toBeVisible();
      const [first, second] = invoices as [MonthInvoice, MonthInvoice];
      const rows = rowsOf(text('invoices.title'));
      await expect(rows).toHaveCount(2);
      await expect(rows.nth(0).getByRole('cell')).toHaveText([
        first.number,
        text('invoiceStatus.superseded'),
        words.date(first.issueDate),
        text('invoices.supersededBy', { number: second.number }),
        walk.totals[0],
      ]);
      await expect(rows.nth(0).locator('s')).toHaveText(walk.totals[0]);
      await expect(rows.nth(1).getByRole('cell')).toHaveText([
        second.number,
        text('invoiceStatus.issued') + text('invoiceStatus.current'),
        words.date(second.issueDate),
        text('invoices.corrects', { number: first.number }),
        walk.totals[1],
      ]);
      await expect(rows.nth(1).locator('s')).toHaveCount(0);
    };

    await test.step(`customers in ${language}`, async () => {
      await openSite('/');
      if (language === 'ja') {
        await page.getByRole('tab', { name: '日本語' }).click();
      }
      const [customers] = (await reading([customersPath], () =>
        page.getByRole('link', { name: text(tenant === 'tenant-a' ? 'retailer.a' : 'retailer.b') }).click(),
      )) as [Customer[]];
      expect(customers).toHaveLength(1);
      customer = customers[0]!;
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('customers.title'));
      await expect(rowsOf(text('customers.title')).getByRole('cell')).toHaveText([
        customer.code,
        customer.name,
        text('customers.invoicesLink'),
      ]);
      await atBothWidths('customers');
    });

    const monthPath = (month: string) => `/t/${tenant}/customers/${customer.id}/invoices?month=${month}`;

    await test.step(`the month's invoices in ${language}`, async () => {
      [invoices] = (await reading([monthPath('2026-11'), customersPath], () =>
        page.getByRole('link', { name: text('customers.invoicesLink') }).click(),
      )) as [MonthInvoice[]];
      expect(invoices.map(({ status }) => status)).toEqual(['superseded', 'issued']);
      await expectNovember();
      await atBothWidths('invoices');
    });

    await test.step(`October, a month with no invoice, in ${language}`, async () => {
      const [none] = await reading([monthPath('2026-10')], () =>
        page.getByRole('button', { name: text('invoices.previousMonth') }).click(),
      );
      expect(none).toEqual([]);
      await expect(page.getByText(words.october, { exact: true })).toBeVisible();
      await expect(page.getByText(text('invoices.empty', { month: words.october }))).toBeVisible();

      await reading([monthPath('2026-11')], () =>
        page.getByRole('button', { name: text('invoices.nextMonth') }).click(),
      );
      await expectNovember();
    });

    await test.step(`the correction in ${language}`, async () => {
      const [first, second] = invoices as [MonthInvoice, MonthInvoice];
      [invoice] = (await reading([`/t/${tenant}/invoices/${second.id}`], () =>
        page.getByRole('link', { name: second.number, exact: true }).click(),
      )) as [Invoice];

      // The invoice it corrects: the notice's link leads to it.
      expect(invoice.correctsInvoiceId).toBe(first.id);
      await expect(page.getByText(text('invoice.correction.title'))).toBeVisible();
      await expect(page.getByRole('link', { name: text('invoice.correction.link') })).toHaveAttribute(
        'href',
        `/t/${tenant}/invoices/${first.id}`,
      );
      await expect(page.getByRole('link', { name: text('correction.fromInvoice') })).toHaveAttribute(
        'href',
        `/t/${tenant}/customers/${customer.id}/correction?month=2026-11`,
      );

      // The six items of a qualified invoice (SPEC.md rule I2), and the invoice's own number, date and status.
      await expect(fact(text('invoices.number'))).toHaveText(invoice.number);
      await expect(fact(text('invoices.issueDate'))).toHaveText(words.date(invoice.issueDate));
      await expect(fact(text('invoice.period'))).toHaveText(words.period);
      await expect(page.getByText(text('invoiceStatus.current'), { exact: true })).toBeVisible();
      await expect(page.getByText(invoice.seller.legalName, { exact: true })).toBeVisible();
      await expect(page.getByText(invoice.seller.registrationNumber, { exact: true })).toBeVisible();
      const buyer = text('invoice.buyerName', { name: invoice.buyer.name });
      await expect(page.getByText(buyer, { exact: true })).toBeVisible();

      const kinds = { Ppa: text('invoice.kindPpa'), TopUp: text('invoice.kindTopUp') };
      const rows = rowsOf(text('invoice.lines'));
      await expect(rows).toHaveCount(walk.lines.length);
      for (const [index, [energy, unitPrice, amount]] of walk.lines.entries()) {
        const line = invoice.lines[index]!;
        await expect(rows.nth(index).getByRole('cell')).toHaveText([
          line.siteCode,
          kinds[line.kind] + line.description,
          energy,
          unitPrice,
          '10%',
          amount,
        ]);
      }

      const taxes = page.getByRole('table', { name: text('invoice.byTaxRate') }).getByRole('row');
      await expect(taxes).toHaveText([
        text('invoice.taxableAt', { rate: '10%' }) + walk.taxable,
        text('invoice.taxAt', { rate: '10%' }) + walk.tax,
        text('invoice.total') + walk.totals[1],
      ]);
      const amountDue = page.locator('p', { hasText: text('invoice.amountDue') });
      await expect(amountDue.locator('xpath=following-sibling::p[1]')).toHaveText(walk.totals[1]);

      // Rule I3: the issue date is the approval's date in Japan.
      expect(inJapan(invoice.approval.approvedAtUtc).date).toBe(invoice.issueDate);
      await expect(fact(text('invoice.approvedBy'))).toHaveText(invoice.approval.approvedBy);
      await expect(fact(text('invoice.approvedAt'))).toHaveText(
        text('invoice.jstTime', { time: words.jstTime(invoice.approval.approvedAtUtc) }),
      );
      await atBothWidths('invoice', text('invoice.lines'));
    });

    await test.step(`the run behind it in ${language}`, async () => {
      const [run] = (await reading([`/t/${tenant}/runs/${invoice.settlementRunId}`, customersPath], () =>
        page.getByRole('link', { name: text('invoice.run') }).click(),
      )) as [Run];
      await expect(page.getByRole('heading', { level: 1 })).toHaveText(text('run.title'));
      const time = text('invoice.jstTime', { time: words.jstTime(run.createdAtUtc) });
      await expect(page.getByText(text('run.calculated', { month: words.november, time }))).toBeVisible();

      await expect(page.locator('.run__totals > *')).toHaveText([
        `${text('run.generation')}${walk.generation} kWh`,
        `${text('run.allocated')}${walk.allocated} kWh`,
        `${text('run.surplus')}${walk.surplus} kWh`,
      ]);
      await expect(
        page.getByRole('img', {
          name: text('run.splitBar', { allocated: `${walk.allocated} kWh`, surplus: `${walk.surplus} kWh` }),
        }),
      ).toBeVisible();

      const rows = rowsOf(text('run.bySite'));
      await expect(rows).toHaveCount(walk.sites.length);
      for (const [index, figures] of walk.sites.entries()) {
        await expect(rows.nth(index).getByRole('cell')).toHaveText([run.sites[index]!.code, ...figures, '']);
      }
      await atBothWidths('run', text('run.bySite'));
    });

    await test.step(`back to the month by the breadcrumb in ${language}`, async () => {
      await reading([monthPath('2026-11'), customersPath], () =>
        page.getByRole('link', { name: `${customer.name} · ${words.november}` }).click(),
      );
      await expectNovember();
    });

    // Home's, which wakes the database, then one read per view: the customers; the month with its customer's name; October and back; the invoice; the run
    // with its customer's name; and the month again.
    expect(await apiRequests.sent()).toHaveLength(11);
  });
}
