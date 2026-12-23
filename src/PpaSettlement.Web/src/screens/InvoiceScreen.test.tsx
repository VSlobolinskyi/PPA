import { act, cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import type { InvoiceItem, InvoiceLineItem } from '../api/invoices';
import { payloads } from '../i18n';
import { answer, renderAt, showPayloads, showTestText } from '../test/page';

const invoiceId = 'd990109f-5892-4989-9fe7-6b18b1856921';
const correctedId = 'cf125448-cf6b-4a5e-9c1f-f2fe2372f9fe';
const correctionId = 'e1a2b3c4-5892-4989-9fe7-6b18b1856922';
const customerId = '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60';
const runId = '11111111-2222-4333-8444-555555555555';
const screenPath = `/t/tenant-a/invoices/${invoiceId}`;

const ppaLine: InvoiceLineItem = {
  siteCode: 'S01',
  kind: 'Ppa',
  description: 'Electricity, PPA share, site S01, 2026-11',
  energyWh: 295730,
  unitPriceYenPerKwh: 18.4,
  taxRatePercent: 10,
  amountYen: 5441,
};

const issued: InvoiceItem = {
  id: invoiceId,
  customerId,
  number: 'tenant-a-202611-C01-2',
  status: 'issued',
  issueDate: '2026-12-20',
  approval: { approvedBy: 'Seed Approver (synthetic)', approvedAtUtc: '2026-12-19T15:30:00Z' },
  correctsInvoiceId: null,
  correctedByInvoiceId: null,
  billingMonth: '2026-11',
  settlementRunId: runId,
  createdAtUtc: '2026-12-19T14:00:00Z',
  // Not the sum of the lines or of the tax lines below, so a figure the page added up itself would differ.
  totalYen: 50905,
  seller: { legalName: 'Example Retail A (synthetic)', registrationNumber: 'T0000000000001' },
  period: { from: '2026-11-01', to: '2026-11-30' },
  buyer: { name: 'Sample Buyer A (synthetic)' },
  lines: [
    ppaLine,
    {
      ...ppaLine,
      kind: 'TopUp',
      description: 'Electricity, top-up, site S01, 2026-11',
      energyWh: 359470,
      unitPriceYenPerKwh: 24.85,
      amountYen: 8932,
    },
    { ...ppaLine, siteCode: 'S02', description: 'Electricity, PPA share, site S02, 2026-11', taxRatePercent: 8 },
  ],
  taxLines: [
    { taxRatePercent: 8, taxableAmountYen: 5442, taxYen: 435 },
    { taxRatePercent: 10, taxableAmountYen: 14373, taxYen: 1437 },
  ],
};

const fetchMock = vi.fn<typeof fetch>();

beforeEach(async () => {
  vi.stubGlobal('fetch', fetchMock);
  await showTestText();
});

afterEach(async () => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
  await showPayloads('en');
});

/** Shows the invoice the API answers with, and waits for its document. */
async function showInvoice(invoice: InvoiceItem): Promise<void> {
  fetchMock.mockResolvedValueOnce(answer(200, invoice));
  renderAt(screenPath);
  await screen.findByText(invoice.seller.legalName);
}

/** The value beside a term, in whichever of the document's lists holds it. */
function valueOf(term: string): string | null | undefined {
  return screen.queryByText(term, { selector: 'dt' })?.nextElementSibling?.textContent;
}

function lineCells(): (string | null)[][] {
  const table = screen.getByRole('table', { name: 'invoice.lines' });
  return within(table)
    .getAllByRole('row')
    .slice(1)
    .map((row) => within(row).getAllByRole('cell').map((cell) => cell.textContent));
}

describe('the six items of a qualified invoice', () => {
  beforeEach(() => showInvoice(issued));

  test("1. the seller's name and registration number", () => {
    const seller = screen.getByText('invoice.from').closest('section')!;
    expect(within(seller).getByText('Example Retail A (synthetic)')).toBeTruthy();
    expect(within(seller).getByText('invoice.registrationNumber')).toBeTruthy();
    expect(within(seller).getByText('T0000000000001')).toBeTruthy();
  });

  test('2. the period supplied', () => {
    expect(valueOf('invoice.period')).toBe('November 1\u2009–\u200930, 2026');
  });

  test('3. what each line supplied, with its energy, unit price, rate and amount', () => {
    expect(lineCells()).toEqual([
      ['S01', 'invoice.kindPpaElectricity, PPA share, site S01, 2026-11', '295.730', '¥18.40', '10%', '¥5,441'],
      ['S01', 'invoice.kindTopUpElectricity, top-up, site S01, 2026-11', '359.470', '¥24.85', '10%', '¥8,932'],
      ['S02', 'invoice.kindPpaElectricity, PPA share, site S02, 2026-11', '295.730', '¥18.40', '8%', '¥5,441'],
    ]);
  });

  test('4. and 5. for each tax rate, the taxable amount with its rate, and the tax', () => {
    const table = screen.getByRole('table', { name: 'invoice.byTaxRate' });
    expect(within(table).getAllByRole('row').map((row) => [...row.children].map((cell) => cell.textContent))).toEqual([
      ['invoice.taxableAt 8%', '¥5,442'],
      ['invoice.taxAt 8%', '¥435'],
      ['invoice.taxableAt 10%', '¥14,373'],
      ['invoice.taxAt 10%', '¥1,437'],
      ['invoice.total', '¥50,905'],
    ]);
  });

  test("6. the buyer's name", () => {
    const buyer = screen.getByText('invoice.billedTo').closest('section')!;
    expect(within(buyer).getByText('invoice.buyerName Sample Buyer A (synthetic)')).toBeTruthy();
  });
});

describe('the document', () => {
  test("reads the invoice, and shows the amount due as the answer's own total", async () => {
    await showInvoice(issued);

    expect(fetchMock.mock.calls.map(([input]) => input)).toEqual([screenPath]);
    expect(screen.getByText('invoice.amountDue').nextElementSibling?.textContent).toBe('¥50,905');
    expect(screen.getByRole('heading', { level: 1, name: 'invoice.title' })).toBeTruthy();
    expect(screen.getByText('invoice.qualified')).toBeTruthy();
    expect(screen.getByText('invoice.rounding')).toBeTruthy();
    expect(valueOf('invoices.number')).toBe('tenant-a-202611-C01-2');
  });

  test('an issued invoice shows its issue date, who approved it, and when in Japan', async () => {
    await showInvoice(issued);

    expect(valueOf('invoices.issueDate')).toBe('December 20, 2026');
    expect(valueOf('invoice.approvedBy')).toBe('Seed Approver (synthetic)');
    expect(valueOf('invoice.approvedAt')).toBe('invoice.jstTime December 20, 2026 at 00:30');
    expect(screen.getByText('invoiceStatus.issued')).toBeTruthy();
    expect(screen.getByText('invoiceStatus.current')).toBeTruthy();
  });

  test('a draft shows its tag, and neither an issue date nor an approval', async () => {
    await showInvoice({ ...issued, status: 'draft', issueDate: null, approval: null });

    expect(screen.getByText('invoiceStatus.draft')).toBeTruthy();
    expect(screen.queryByText('invoiceStatus.current')).toBeNull();
    expect(screen.queryByText('invoices.issueDate')).toBeNull();
    expect(screen.queryByText('invoice.approval')).toBeNull();
    expect(screen.queryByText('invoice.approvedAt')).toBeNull();
  });

  test("the breadcrumb leads back to the customer's month, and the document on to its run", async () => {
    await showInvoice(issued);

    const breadcrumb = screen.getByRole('navigation', { name: 'customers.breadcrumb' });
    expect(within(breadcrumb).getAllByRole('link').map((link) => [link.textContent, link.getAttribute('href')])).toEqual([
      ['demo.breadcrumb', '/t/tenant-a/customers'],
      ['retailer.a', '/t/tenant-a/customers'],
      ['Sample Buyer A (synthetic) · November 2026', `/t/tenant-a/customers/${customerId}/invoices?month=2026-11`],
    ]);
    expect(within(breadcrumb).getByText('tenant-a-202611-C01-2')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'invoice.run' }).getAttribute('href')).toBe(`/t/tenant-a/runs/${runId}`);
  });
});

describe("the correction chain's notices", () => {
  test('an invoice alone in its chain has none', async () => {
    await showInvoice(issued);

    expect(screen.queryByText('invoice.correction.title')).toBeNull();
    expect(screen.queryByText('invoice.superseded.title')).toBeNull();
    expect(screen.queryByRole('link', { name: 'correction.fromInvoice' })).toBeNull();
  });

  test.each([
    ['the current correction', { correctsInvoiceId: correctedId }],
    ['a superseded invoice', { status: 'superseded', correctedByInvoiceId: correctionId }],
    [
      'an invoice in the middle of a chain',
      { status: 'superseded', correctsInvoiceId: correctedId, correctedByInvoiceId: correctionId },
    ],
  ] as const)('%s has one link to the two invoices side by side', async (_, chain) => {
    await showInvoice({ ...issued, ...chain });

    expect(screen.getByRole('link', { name: 'correction.fromInvoice' }).getAttribute('href')).toBe(
      `/t/tenant-a/customers/${customerId}/correction?month=2026-11`,
    );
  });

  test('a correction still a draft has no link to a comparison', async () => {
    await showInvoice({ ...issued, status: 'draft', issueDate: null, approval: null, correctsInvoiceId: correctedId });

    expect(screen.getByRole('link', { name: 'invoice.correction.link' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'correction.fromInvoice' })).toBeNull();
  });

  test('a correction says so, and links to the invoice it corrects', async () => {
    await showInvoice({ ...issued, correctsInvoiceId: correctedId });

    expect(screen.getByText('invoice.correction.title').closest('.cds--actionable-notification--info')).not.toBeNull();
    expect(screen.getByRole('link', { name: 'invoice.correction.link' }).getAttribute('href')).toBe(
      `/t/tenant-a/invoices/${correctedId}`,
    );
    expect(screen.queryByText('invoice.superseded.title')).toBeNull();
  });

  test('a superseded invoice warns so, links to its correction, and is not Current', async () => {
    await showInvoice({ ...issued, status: 'superseded', correctedByInvoiceId: correctionId });

    expect(screen.getByText('invoice.superseded.title').closest('.cds--actionable-notification--warning')).not.toBeNull();
    expect(screen.getByRole('link', { name: 'invoice.superseded.link' }).getAttribute('href')).toBe(
      `/t/tenant-a/invoices/${correctionId}`,
    );
    expect(screen.getByText('invoiceStatus.superseded')).toBeTruthy();
    expect(screen.queryByText('invoiceStatus.current')).toBeNull();
    expect(screen.queryByText('invoice.correction.title')).toBeNull();
  });

  test('an invoice in the middle of a chain has both', async () => {
    await showInvoice({
      ...issued,
      status: 'superseded',
      correctsInvoiceId: correctedId,
      correctedByInvoiceId: correctionId,
    });

    expect(screen.getByRole('link', { name: 'invoice.correction.link' })).toBeTruthy();
    expect(screen.getByRole('link', { name: 'invoice.superseded.link' })).toBeTruthy();
  });
});

describe("the API's text is shown as it came", () => {
  test("a line's English description is unchanged with the Japanese text on screen", async () => {
    await showPayloads('ja');
    await showInvoice(issued);

    expect(screen.getByRole('heading', { level: 1, name: payloads.ja['invoice.title'] })).toBeTruthy();
    expect(screen.getByText('Electricity, PPA share, site S01, 2026-11').textContent).toBe(ppaLine.description);
    expect(screen.getByText('2026年11月1日～2026年11月30日')).toBeTruthy();
    expect(screen.getAllByText('￥50,905')).toHaveLength(2);
  });

  test('markup in a description or a name is text, not elements', async () => {
    await showInvoice({
      ...issued,
      buyer: { name: '<b>buyer</b> {{name}} $t(invoice.title)' },
      lines: [{ ...ppaLine, description: '<b>x</b>' }],
    });

    expect(screen.getByText('<b>x</b>')).toBeTruthy();
    expect(screen.getByText('invoice.buyerName <b>buyer</b> {{name}} $t(invoice.title)')).toBeTruthy();
    expect(document.querySelector('b')).toBeNull();
  });

  test('full-width and half-width characters in a description are kept', async () => {
    const description = '電力　ＰＰＡ　ｻｲﾄ①';
    await showInvoice({ ...issued, lines: [{ ...ppaLine, description }] });

    expect(document.querySelector('.invoice__description')?.textContent).toBe(description);
  });
});

describe('what the screen cannot show', () => {
  test.each([`/t/tenant-a/invoices/tenant-a-202611-C01-2`, `/t/tenant-a/invoices/${invoiceId}0`, `/t/no%20such/invoices/${invoiceId}`])(
    'a path that can name no invoice, %s, is not found, with no request',
    async (path) => {
      renderAt(path);
      await act(async () => {});

      expect(screen.getByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
      expect(fetchMock).not.toHaveBeenCalled();
    },
  );

  test('an invoice the API does not know is not found', async () => {
    fetchMock.mockResolvedValueOnce(answer(404));
    renderAt(screenPath);

    expect(await screen.findByRole('heading', { level: 1, name: 'notFound.title' })).toBeTruthy();
  });

  test.each([
    ['a list', [issued]],
    ['an invoice without its customer', { ...issued, customerId: undefined }],
    ['an id that is not a GUID', { ...issued, id: '../runs' }],
    ["a customer's id that is not a GUID", { ...issued, customerId: '../runs' }],
    ["a run's id that is not a GUID", { ...issued, settlementRunId: `${runId}/..` }],
    ["a corrected invoice's id that is not a GUID", { ...issued, correctsInvoiceId: '' }],
    ["a correction's id that is not a GUID", { ...issued, correctedByInvoiceId: 'tenant-a-202611-C01-3' }],
    ['an invoice without its lines', { ...issued, lines: null }],
    ['a line of a kind the page does not know', { ...issued, lines: [{ ...ppaLine, kind: 'Fee' }] }],
    ['an approval time not marked UTC', { ...issued, approval: { approvedBy: 'A', approvedAtUtc: '2026-12-19T15:30:00' } }],
  ])('a 200 whose body is not an invoice, %s, shows the error state', async (_, body) => {
    fetchMock.mockResolvedValueOnce(answer(200, body));
    renderAt(screenPath);

    expect((await screen.findByRole('alert')).textContent).toContain('state.error.title');
    expect(screen.getByRole('button', { name: 'state.error.retry' })).toBeTruthy();
  });
});
