import { cleanup, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import file from '../demo/demo-month.json';
import { renderAt, showPayloads, showTestText } from '../test/page';

// The figures of steps 1 to 3 and 5 are typed by hand, from SPEC.md section 9.1 and the seed's invoice.

const fetchMock = vi.fn<typeof fetch>();
const { customerId, invoice } = file['tenant-a'];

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
const step = (title: string) => {
  const heading = main().getByRole('heading', { level: 2, name: title });
  return within(heading.closest('li')!);
};
const textsOf = (elements: Iterable<Element>) => [...elements].map((element) => element.textContent);
const rowsOf = (table: HTMLElement) =>
  within(table)
    .getAllByRole('row')
    .slice(1)
    .map((row) => textsOf(row.children));

describe('How it works', () => {
  test('goes from the meters to the invoice in six numbered steps, and reads no data', () => {
    renderAt('/how-it-works');

    expect(main().getByRole('heading', { level: 1, name: 'how.title' })).toBeTruthy();
    const steps = [...screen.getByRole('main').querySelectorAll('.how__steps > li')];
    expect(steps.map((item) => textsOf([...item.children].slice(0, 2)))).toEqual([
      ['1', 'how.meters.title'],
      ['2', 'how.share.title'],
      ['3', 'how.fixed.title'],
      ['4', 'how.month.title 1,440'],
      ['5', 'how.price.title'],
      ['6', 'how.approve.title'],
    ]);
    expect(fetchMock).not.toHaveBeenCalled();
  });

  test('step 1 reads the meters', () => {
    renderAt('/how-it-works');

    const panel = step('how.meters.title');
    expect(panel.getByText('how.meters.body 12:00 12:30 1,000 400 700 200 1,300')).toBeTruthy();
    expect(textsOf(panel.getAllByRole('definition'))).toEqual(['1,000 Wh', '1,300 Wh', '300 Wh']);
  });

  test("step 2 shares the solar by demand, to the plant's output", () => {
    renderAt('/how-it-works');

    const panel = step('how.share.title');
    expect(panel.getByText('how.share.body 2 1,000')).toBeTruthy();
    expect(rowsOf(panel.getByRole('table', { name: 'how.share.title' }))).toEqual([
      ['site.name 1', '400', '307.69', '307', '+1', '308'],
      ['site.name 2', '700', '538.46', '538', '–', '538'],
      ['site.name 3', '200', '153.85', '153', '+1', '154'],
      ['column.total', '1,300', '1,000.00', '998', '+2', '1,000'],
    ]);
  });

  test('step 3 sets both ways side by side, as bars and as tables', () => {
    renderAt('/how-it-works');

    const panel = step('how.fixed.title');
    expect(panel.getByText('how.fixed.body site.name 1 500 400 100 site.name 2 site.name 2')).toBeTruthy();

    const figures = (chart: string) =>
      textsOf(panel.getByRole('img', { name: chart }).querySelectorAll('.bar-rows__figure'));
    expect(figures('how.fixed.demandChart')).toEqual(['308 + 92', '538 + 162', '154 + 46', '0']);
    expect(figures('how.fixed.fixedChart')).toEqual(['400 + 0', '300 + 400', '200 + 0', '100']);
    // Of a whole width of 700 Wh, site 2's use.
    const [first] = panel.getByRole('img', { name: 'how.fixed.demandChart' }).querySelectorAll('.bar-rows__bar');
    const widths = [...first!.children].map((part) => Number.parseFloat((part as HTMLElement).style.inlineSize));
    expect(widths[0]).toBeCloseTo(44, 3);
    expect(widths[1]).toBeCloseTo(13.143, 3);

    expect(rowsOf(panel.getByRole('table', { name: 'how.fixed.demandTable', hidden: true }))).toEqual([
      ['site.name 1', '308', '92', '0'],
      ['site.name 2', '538', '162', '0'],
      ['site.name 3', '154', '46', '0'],
      ['column.total', '1,000', '300', '0'],
    ]);
    expect(rowsOf(panel.getByRole('table', { name: 'how.fixed.fixedTable', hidden: true }))).toEqual([
      ['site.name 1', '400', '0', '100'],
      ['site.name 2', '300', '400', '0'],
      ['site.name 3', '200', '0', '0'],
      ['column.total', '900', '400', '100'],
    ]);
  });

  test("step 4 gives the month's totals under its grid", () => {
    renderAt('/how-it-works');

    const panel = step('how.month.title 1,440');
    expect(panel.getByText('how.month.body November 1,440')).toBeTruthy();
    expect(panel.getByRole('slider', { name: 'how.month.chart November' })).toBeTruthy();
    expect(textsOf(panel.getAllByRole('definition'))).toEqual([
      '1,560.000 kWh',
      '951.338 kWh',
      '1,158.012 kWh',
      '608.662 kWh',
    ]);
  });

  test("step 5 prices the invoice's lines to its total, and taxes them once", () => {
    renderAt('/how-it-works');

    const panel = step('how.price.title');
    // 544 + 893 + 901 + 1,483 + 305 + 500 by line, against 4,627 on the total.
    expect(panel.getByText('how.price.body ¥4,626 ¥1')).toBeTruthy();
    expect(rowsOf(panel.getByRole('table', { name: 'how.price.title' }))).toEqual([
      ['site.name 1', 'line.solar', '295.730\u00a0× ¥18.40', '5,441.43', '¥5,441'],
      ['site.name 1', 'line.topUp', '359.470\u00a0× ¥24.85', '8,932.83', '¥8,932'],
      ['site.name 2', 'line.solar', '489.823\u00a0× ¥18.40', '9,012.74', '¥9,012'],
      ['site.name 2', 'line.topUp', '597.127\u00a0× ¥24.85', '14,838.61', '¥14,838'],
      ['site.name 3', 'line.solar', '165.785\u00a0× ¥18.40', '3,050.44', '¥3,050'],
      ['site.name 3', 'line.topUp', '201.415\u00a0× ¥24.85', '5,005.16', '¥5,005'],
      ['how.price.subtotal', '¥46,278'],
      ['how.price.tax 10%', '4,627.80', '¥4,627'],
      ['column.total', '¥50,905'],
    ]);
    const linesYen = invoice.lines.reduce((sum, { amountYen }) => sum + amountYen, 0);
    expect(linesYen).toBe(46278);
    expect(linesYen + invoice.taxYen).toBe(invoice.totalYen);
  });

  test('step 6 leads to the current invoice and to what it corrected, by customer and month', () => {
    renderAt('/how-it-works');

    const panel = step('how.approve.title');
    const customer = `/t/tenant-a/customers/${customerId}`;
    expect(panel.getByRole('link', { name: 'how.approve.open' }).getAttribute('href')).toBe(
      `${customer}/current-invoice?month=2026-11`,
    );
    expect(panel.getByRole('link', { name: 'how.approve.corrected' }).getAttribute('href')).toBe(
      `${customer}/correction?month=2026-11`,
    );
  });

  test.each(['en', 'ja'] as const)('fills every value its texts take, in %s', async (language) => {
    await showPayloads(language);
    renderAt('/how-it-works');

    expect(screen.getByRole('main').textContent).not.toMatch(/\{\{|undefined|NaN/);
  });
});
