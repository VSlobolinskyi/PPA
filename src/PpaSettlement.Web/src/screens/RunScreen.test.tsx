import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { InvoiceItem } from '../api/invoices';
import type { RunItem } from '../api/runs';
import { payloads } from '../i18n';
import { answer, currentPath, renderAt, showPayloads, showTestText } from '../test/page';

const runId = 'b01f6e94-f8da-4aaa-a692-cf8e372fa3fe';
const customerId = '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60';
const invoiceId = 'd990109f-5892-4989-9fe7-6b18b1856921';
const screenPath = `/t/tenant-b/runs/${runId}`;
const customersPath = '/t/tenant-b/customers';
const monthPath = `/t/tenant-b/customers/${customerId}/invoices?month=2026-11`;

const run: RunItem = {
  id: runId,
  customerId,
  billingMonth: '2026-11',
  createdAtUtc: '2026-12-19T15:06:00Z',
  generationWh: 1560000,
  surplusWh: 657018,
  // The largest site is not the first.
  sites: [
    { code: 'S01', consumptionWh: 655200, ppaWh: 313373, topUpWh: 341827 },
    { code: 'S02', consumptionWh: 1086950, ppaWh: 420604, topUpWh: 666346 },
    { code: 'S03', consumptionWh: 367200, ppaWh: 169005, topUpWh: 198195 },
  ],
};

const customers = [
  { id: '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e61', code: 'C00', name: 'Another Buyer (synthetic)' },
  // The same id in capitals: a GUID's letters mean the same in either case.
  { id: customerId.toUpperCase(), code: 'C01', name: 'Sample Buyer B (synthetic)' },
];

const fetchMock = vi.fn<typeof fetch>();
/** What each path answers; a path not listed never answers. */
let answers: Map<string, () => Response>;

beforeEach(async () => {
  answers = new Map([
    [screenPath, () => answer(200, run)],
    [customersPath, () => answer(200, customers)],
  ]);
  fetchMock.mockImplementation((input) => {
    const reply = answers.get(String(input));
    return reply ? Promise.resolve(reply()) : new Promise<Response>(() => {});
  });
  vi.stubGlobal('fetch', fetchMock);
  await showTestText();
});

afterEach(async () => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  await showPayloads('en');
});

async function settle(): Promise<void> {
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 0));
  });
}

/** Shows the screen with `body` as the API's answer for the run, once both reads have settled. */
async function showRun(body: unknown = run): Promise<void> {
  answers.set(screenPath, () => answer(200, body));
  renderAt(screenPath);
  await settle();
}

/** The figure in the Tile under a label. */
function tileFigure(label: string): string | null | undefined {
  return screen.getByText(label, { selector: '.run__total-label' }).nextElementSibling?.textContent;
}

/** The parts a bar draws, in order, each with its share of the bar's width in percent; the rest of the track is none. */
function partsOf(bar: Element | null): { part: string; width: number }[] {
  const shares = [...bar!.children].map((element) => ({
    part: element.className,
    grow: Number((element as HTMLElement).style.flexGrow),
  }));
  const whole = shares.reduce((sum, { grow }) => sum + grow, 0);
  return shares
    .filter(({ part }) => part !== 'run__rest')
    .map(({ part, grow }) => ({ part: part.replace('run__part run__part--', ''), width: (grow / whole) * 100 }));
}

function splitBar(): Element {
  return screen.getByRole('img', { name: /^run\.splitBar/ });
}

function siteRows(): HTMLElement[] {
  return within(screen.getByRole('table', { name: 'run.bySite' })).getAllByRole('row').slice(1);
}

function siteBars(): (Element | null)[] {
  return siteRows().map((row) => row.querySelector('.run__bar'));
}

describe("the month's figures", () => {
  test('the generation and the surplus as the API answers them, in kWh to 3 decimals', async () => {
    await showRun();

    expect(tileFigure('run.generation')).toBe('1,560.000 kWh');
    expect(tileFigure('run.surplus')).toBe('657.018 kWh');
  });

  test("the allocated total is the sum of the sites' PPA shares", async () => {
    // In a real run the sum equals generation minus surplus, so only a surplus that breaks this tells the two apart.
    await showRun({ ...run, surplusWh: 657000 });

    expect(tileFigure('run.allocated')).toBe('902.982 kWh');
  });

  test("the heading, the month, and the run's time in Japan, labelled", async () => {
    await showRun();

    expect(screen.getByRole('heading', { level: 1, name: 'run.title' })).toBeTruthy();
    // 15:06 UTC is already the next day in Japan.
    expect(screen.getByText('run.calculated November 2026 invoice.jstTime December 20, 2026 at 00:06')).toBeTruthy();
  });
});

describe('the bars', () => {
  test('the split bar divides the generation into the allocated total and the surplus, and says so in words', async () => {
    await showRun();

    expect(splitBar().getAttribute('aria-label')).toBe('run.splitBar 902.982 kWh 657.018 kWh');
    expect(partsOf(splitBar())).toEqual([
      { part: 'ppa', width: expect.closeTo(57.883, 2) },
      { part: 'surplus', width: expect.closeTo(42.117, 2) },
    ]);
    expect(screen.getByText('run.rule')).toBeTruthy();
  });

  test("each site's row in the API's order: consumption, PPA share and top-up", async () => {
    const [first, second, third] = run.sites;
    await showRun({ ...run, sites: [third, first, second] });

    expect(siteRows().map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent))).toEqual([
      ['S03', '367.200', '169.005', '198.195', ''],
      ['S01', '655.200', '313.373', '341.827', ''],
      ['S02', '1,086.950', '420.604', '666.346', ''],
    ]);
  });

  test("each site's bar is scaled to the largest site's consumption", async () => {
    await showRun();

    const parts = (ppa: number, topUp: number) => [
      { part: 'ppa', width: expect.closeTo(ppa, 2) },
      { part: 'topup', width: expect.closeTo(topUp, 2) },
    ];
    expect(siteBars().map(partsOf)).toEqual([parts(28.83, 31.448), parts(38.696, 61.304), parts(15.549, 18.234)]);
  });

  test("a site's bar is hidden from a screen reader, which reads the row's figures, and its column is named", async () => {
    await showRun();

    expect(siteBars().map((bar) => bar?.getAttribute('aria-hidden'))).toEqual(['true', 'true', 'true']);
    const header = screen.getByRole('columnheader', { name: 'run.siteBar' });
    expect(within(header).getByText('run.siteBar').className).toBe('cds--visually-hidden');
  });

  test('a part of nothing is not drawn: in a month with no generation, and at a site with no consumption', async () => {
    await showRun({
      ...run,
      generationWh: 0,
      surplusWh: 0,
      sites: [
        { code: 'S01', consumptionWh: 0, ppaWh: 0, topUpWh: 0 },
        { code: 'S02', consumptionWh: 500, ppaWh: 0, topUpWh: 500 },
      ],
    });

    expect(tileFigure('run.allocated')).toBe('0.000 kWh');
    expect(partsOf(splitBar())).toEqual([]);
    expect(siteBars().map(partsOf)).toEqual([[], [{ part: 'topup', width: 100 }]]);
  });

  test('a part above zero is drawn however small, and the bar still adds up to its scale', async () => {
    await showRun({
      ...run,
      sites: [
        { code: 'S01', consumptionWh: 1000000, ppaWh: 999999, topUpWh: 1 },
        { code: 'S02', consumptionWh: 2, ppaWh: 1, topUpWh: 1 },
      ],
    });

    const smallest = { part: 'topup', width: expect.closeTo(0.0001, 6) };
    expect(siteBars().map(partsOf)).toEqual([
      [{ part: 'ppa', width: expect.closeTo(99.9999, 6) }, smallest],
      [{ part: 'ppa', width: expect.closeTo(0.0001, 6) }, smallest],
    ]);
  });

  test('where no site consumed anything, each site has an empty bar and all the generation is surplus', async () => {
    await showRun({ ...run, surplusWh: 1560000, sites: [{ code: 'S01', consumptionWh: 0, ppaWh: 0, topUpWh: 0 }] });

    expect(siteBars().map(partsOf)).toEqual([[]]);
    expect(partsOf(splitBar())).toEqual([{ part: 'surplus', width: 100 }]);
  });
});

describe('the ways to and from the run', () => {
  function breadcrumbLinks(): (string | null)[][] {
    const breadcrumb = screen.getByRole('navigation', { name: 'customers.breadcrumb' });
    return within(breadcrumb).getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')]);
  }

  test("the breadcrumb names the run's customer, and leads to its invoices of the month", async () => {
    await showRun();

    expect(breadcrumbLinks()).toEqual([
      ['demo.breadcrumb', '/t/tenant-a/customers'],
      ['retailer.b', customersPath],
      ['Sample Buyer B (synthetic) · November 2026', monthPath],
    ]);
  });

  test.each([
    ['fails', () => answer(500)],
    ['is of another shape', () => answer(200, [{ id: customerId }])],
    ['does not hold the customer', () => answer(200, customers.slice(0, 1))],
  ])('where the read of the customers %s, the step has a general name and the run still shows', async (_, reply) => {
    answers.set(customersPath, reply);
    await showRun();

    expect(breadcrumbLinks()[2]).toEqual(['invoices.title · November 2026', monthPath]);
    expect(tileFigure('run.allocated')).toBe('902.982 kWh');
    expect(screen.queryByRole('alert')).toBeNull();
  });

  test("a link leads back to the customer's invoices of the month", async () => {
    await showRun();

    expect(screen.getByRole('link', { name: 'run.back November 2026' }).getAttribute('href')).toBe(monthPath);
  });

  test("the invoice's link to its run opens this screen", async () => {
    const invoice: InvoiceItem = {
      id: invoiceId,
      customerId,
      number: 'tenant-b-202611-C01-1',
      status: 'issued',
      issueDate: '2026-12-20',
      approval: null,
      correctsInvoiceId: null,
      correctedByInvoiceId: null,
      billingMonth: '2026-11',
      settlementRunId: runId,
      createdAtUtc: '2026-12-19T15:10:00Z',
      totalYen: 50905,
      seller: { legalName: 'Example Retail B (synthetic)', registrationNumber: 'T0000000000002' },
      period: { from: '2026-11-01', to: '2026-11-30' },
      buyer: { name: 'Sample Buyer B (synthetic)' },
      lines: [],
      taxLines: [],
    };
    answers.set(`/t/tenant-b/invoices/${invoiceId}`, () => answer(200, invoice));
    renderAt(`/t/tenant-b/invoices/${invoiceId}`);
    fireEvent.click(await screen.findByRole('link', { name: 'invoice.run' }));
    await settle();

    expect(currentPath()).toBe(screenPath);
    expect(tileFigure('run.generation')).toBe('1,560.000 kWh');
  });
});

test("in Japanese, the screen shows the Japanese payload's text, with the month and the time in Japanese form", async () => {
  await showPayloads('ja');
  await showRun();

  const text = payloads.ja;
  const time = text['invoice.jstTime'].replace('{{time}}', '2026年12月20日 00:06');
  expect(screen.getByRole('heading', { level: 1, name: text['run.title'] })).toBeTruthy();
  expect(screen.getByText(text['run.calculated'].replace('{{month}}', '2026年11月').replace('{{time}}', time))).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Sample Buyer B (synthetic) · 2026年11月' })).toBeTruthy();
});

describe('what the screen cannot show', () => {
  test.each(['/t/tenant-b/runs/latest', `${screenPath}0`, `/t/no%20such/runs/${runId}`])(
    'a path that can name no run, %s, is not found, with no request',
    async (path) => {
      renderAt(path);
      await settle();

      expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );

  test('a run the API does not know is not found', async () => {
    answers.set(screenPath, () => answer(404));
    renderAt(screenPath);

    expect(await screen.findByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
  });

  test.each([
    ['a list', [run]],
    ["a customer's id that is not a GUID", { ...run, customerId: '../invoices' }],
    ['a month that is none', { ...run, billingMonth: '2026-13' }],
    ['a time not marked UTC', { ...run, createdAtUtc: '2026-12-19T15:06:00' }],
    ['a run without its surplus', { ...run, surplusWh: undefined }],
    ['a run without its sites', { ...run, sites: null }],
    ["a site's share written as text", { ...run, sites: [{ ...run.sites[0], ppaWh: '313373' }] }],
  ])('a 200 whose body is not a run, %s, shows the error state', async (_, body) => {
    await showRun(body);

    expect(screen.getByRole('alert').textContent).toContain('state.error.title');
    expect(screen.getByRole('button', { name: 'state.error.retry' })).toBeTruthy();
  });
});
