import { cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { approvedAtUtc } from '../demo/approval';
import file from '../demo/demo-month.json';
import { formats } from '../format/format';
import { renderAt, showPayloads, showTestText } from '../test/page';

const fetchMock = vi.fn<typeof fetch>();
const { invoice, sites, surplusWh } = file['tenant-a'];
const { yen, kwh, unitPrice, jstTime } = formats.en;

beforeEach(async () => {
  vi.stubGlobal('fetch', fetchMock);
  fetchMock.mockReturnValue(new Promise<Response>(() => {}));
  await showTestText();
});

afterEach(() => {
  cleanup();
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

const main = () => within(screen.getByRole('main'));
/** The evidence beside the claim that `title` heads. */
const evidence = (title: string) =>
  within(main().getByRole('heading', { level: 2, name: title }).parentElement!.nextElementSibling as HTMLElement);
const textsOf = (elements: HTMLElement[]) => elements.map((element) => element.textContent);

describe('Features', () => {
  test('makes six claims, then says what goes wrong and the details, leads into the demo, and reads no data', () => {
    renderAt('/features');

    expect(main().getByRole('heading', { level: 1, name: 'features.title' })).toBeTruthy();
    expect(textsOf(main().getAllByRole('heading', { level: 2 }))).toEqual([
      'features.trace.title',
      'features.terms.title',
      'features.corrections.title',
      'features.approval.title',
      'features.qualified.title',
      'features.separate.title',
      'features.problems.title',
      'features.details.title',
      'features.closing',
    ]);
    expect(main().getByRole('link', { name: 'shell.openDemo' }).getAttribute('href')).toBe('/t/tenant-a/customers');
    expect(fetchMock).not.toHaveBeenCalled();
  });

  test("traces the invoice's total to its first line of solar, that line's energy and the half-hours", () => {
    renderAt('/features');

    const line = invoice.lines[0]!;
    expect([line.siteCode, line.kind]).toEqual(['S01', 'Ppa']);
    const energy = `${kwh(line.energyWh)} kWh`;
    expect(textsOf(evidence('features.trace.title').getAllByRole('listitem'))).toEqual([
      `${yen(invoice.totalYen)}features.trace.total`,
      `${yen(line.amountYen)}features.trace.line site.name 1 ${energy} ${unitPrice(line.unitPriceYenPerKwh)}`,
      `${energy}features.trace.sum ${file.halfHours.length.toLocaleString('en')}`,
      'features.trace.halfHourfeatures.trace.halfHourBody',
    ]);
  });

  test("sets the two retailers' months side by side", () => {
    renderAt('/features');

    const table = within(main().getByRole('table', { name: 'features.terms.title' }));
    const [head, ...rows] = table.getAllByRole('row');
    expect(textsOf(within(head!).getAllByRole('columnheader'))).toEqual([
      'features.terms.month November 2026',
      'sharing.byDemand',
      'sharing.fixed',
    ]);
    expect(rows.map((row) => textsOf(within(row).getAllByRole('cell')))).toEqual([
      ...sites.map(({ ppaWh }, index) => [
        `site.name ${index + 1}`,
        kwh(ppaWh),
        kwh(file['tenant-b'].sites[index]!.ppaWh),
      ]),
      ['run.surplus', kwh(surplusWh), kwh(file['tenant-b'].surplusWh)],
    ]);
  });

  test("shows the month's two invoices, the first struck out, and what the correction changed", () => {
    renderAt('/features');

    const { corrects, totalYen } = invoice;
    const panel = evidence('features.corrections.title');
    const first = panel.getByText('features.corrections.first 1').parentElement!;
    expect(first.querySelector('s')!.textContent).toBe(yen(corrects.totalYen));
    expect(within(first).getByText('invoiceStatus.superseded')).toBeTruthy();
    const second = panel.getByText('features.corrections.second 2').parentElement!;
    expect(within(second).getByText(yen(totalYen)).closest('s')).toBeNull();
    expect(within(second).getByText('invoiceStatus.current')).toBeTruthy();
    expect(panel.getByText(`features.corrections.hint ${yen(corrects.totalYen - totalYen)}`)).toBeTruthy();
  });

  test('says who approved the invoice, and when', () => {
    renderAt('/features');

    const panel = evidence('features.approval.title');
    expect(textsOf(panel.getAllByRole('definition'))).toEqual([
      'invoiceStatus.draftinvoiceStatus.issued',
      invoice.approvedBy,
      `invoice.jstTime ${jstTime(approvedAtUtc)}`,
    ]);
  });

  test('lists the six items of a qualified invoice, and both retailers apart', () => {
    renderAt('/features');

    expect(textsOf(evidence('features.qualified.title').getAllByRole('listitem'))).toEqual(
      ['seller', 'period', 'supply', 'totals', 'tax', 'buyer'].map((item) => `features.qualified.${item}`),
    );
    expect(textsOf(evidence('features.separate.title').getAllByRole('listitem'))).toEqual([
      'retailer.afeatures.separate.records',
      'retailer.bfeatures.separate.records',
    ]);
  });

  test.each(['en', 'ja'] as const)('fills every value its texts take, in %s', async (language) => {
    await showPayloads(language);
    renderAt('/features');

    expect(screen.getByRole('main').textContent).not.toMatch(/\{\{|undefined|NaN/);
  });
});
