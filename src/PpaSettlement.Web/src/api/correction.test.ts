import { describe, expect, test } from 'vitest';
import { firstInvoice, firstRun, line, listed, secondInvoice, secondRun } from '../test/seededPair';
import { compareInvoices, findCorrection } from './correction';
import type { CustomerInvoiceItem, InvoiceItem } from './invoices';

const first = listed(firstInvoice);
const second = listed(secondInvoice);
const third: CustomerInvoiceItem = {
  ...second,
  id: 'e1a2b3c4-5892-4989-9fe7-6b18b1856922',
  number: 'tenant-a-202611-C01-3',
  correctsInvoiceId: second.id,
};

describe("a month's correction", () => {
  test('is its current invoice beside the one it corrects', () => {
    expect(findCorrection([first, second])).toEqual({ kind: 'found', before: first, after: second });
  });

  test('leaves out a draft that would correct the current invoice', () => {
    const draft: CustomerInvoiceItem = { ...third, status: 'draft', issueDate: null };
    expect(findCorrection([first, second, draft])).toEqual({ kind: 'found', before: first, after: second });
  });

  test('is the last two invoices of a longer chain', () => {
    const middle: CustomerInvoiceItem = { ...second, status: 'superseded' };
    expect(findCorrection([first, middle, third])).toEqual({ kind: 'found', before: middle, after: third });
  });

  test.each<[string, CustomerInvoiceItem[]]>([
    ['no invoice', []],
    ['one issued invoice', [{ ...first, status: 'issued' }]],
    ['a correction still a draft', [{ ...first, status: 'issued' }, { ...second, status: 'draft', issueDate: null }]],
  ])('is none with %s', (_, invoices) => {
    expect(findCorrection(invoices)).toEqual({ kind: 'none' });
  });

  test('is broken when the list does not hold the invoice corrected', () => {
    expect(findCorrection([second])).toEqual({ kind: 'broken' });
  });
});

const before = { invoice: firstInvoice, surplusWh: firstRun.surplusWh };
const after = { invoice: secondInvoice, surplusWh: secondRun.surplusWh };

/** The correction with other lines than the seed's. */
function withLines(...lines: InvoiceItem['lines']) {
  return { ...after, invoice: { ...secondInvoice, lines } };
}

describe('two invoices compared', () => {
  test("the seed's pair: site 2's solar fell by 250 Wh, the surplus rose by it; 5 yen of energy, 1 of tax, 6 in all", () => {
    const comparison = compareInvoices(before, after);

    expect(comparison.lines.map(({ siteCode, kind, changeYen, changed }) => [siteCode, kind, changeYen, changed])).toEqual([
      ['S01', 'Ppa', 0, false],
      ['S01', 'TopUp', 0, false],
      ['S02', 'Ppa', -5, true],
      ['S02', 'TopUp', 0, false],
      ['S03', 'Ppa', 0, false],
      ['S03', 'TopUp', 0, false],
    ]);
    expect(comparison).toMatchObject({
      beforeTaxYen: 4628,
      afterTaxYen: 4627,
      energyYen: -5,
      taxYen: -1,
      totalYen: -6,
      surplusWh: 250,
      solarFell: { siteCode: 'S02', energyWh: 250 },
    });
  });

  test('a top-up line that changed alone is not told as solar', () => {
    const lines = firstInvoice.lines.map((of) => (of.energyWh === 597127 ? line('S02', 'TopUp', 596877, 14832) : of));
    const comparison = compareInvoices(before, { ...withLines(...lines), surplusWh: before.surplusWh });

    expect(comparison.lines.filter(({ changed }) => changed)).toMatchObject([
      { siteCode: 'S02', kind: 'TopUp', changeYen: -6 },
    ]);
    expect(comparison.solarFell).toBeUndefined();
  });

  test('a line on one side only is kept in its place, with the whole amount as its change', () => {
    const [s01Solar, , ...rest] = secondInvoice.lines;
    const comparison = compareInvoices(before, withLines(...rest, s01Solar!, line('S04', 'Ppa', 1000, 18)));

    expect(comparison.lines.map(({ siteCode, kind }) => siteCode + kind)).toEqual([
      ...['S01Ppa', 'S01TopUp', 'S02Ppa', 'S02TopUp', 'S03Ppa', 'S03TopUp', 'S04Ppa'],
    ]);
    expect(comparison.lines[1]).toMatchObject({ after: undefined, changeYen: -8932, changed: true });
    expect(comparison.lines[6]).toMatchObject({ before: undefined, changeYen: 18, changed: true });
    expect(comparison.solarFell).toBeUndefined();
  });

  test('a line whose energy moved by less than a yen is changed', () => {
    const lines = firstInvoice.lines.map((of) => (of.energyWh === 490073 ? line('S02', 'Ppa', 490072, 9017) : of));

    expect(compareInvoices(before, withLines(...lines)).lines[2]).toMatchObject({ changeYen: 0, changed: true });
  });

  test("an invoice's tax is the sum over its rates", () => {
    const taxLines = [
      { taxRatePercent: 8, taxableAmountYen: 1000, taxYen: 80 },
      { taxRatePercent: 10, taxableAmountYen: 1000, taxYen: 100 },
    ];
    const comparison = compareInvoices(before, { ...after, invoice: { ...secondInvoice, taxLines } });

    expect(comparison).toMatchObject({ beforeTaxYen: 4628, afterTaxYen: 180, taxYen: -4448 });
  });

  test.each([
    ['the surplus rose by another amount', before, { ...after, surplusWh: after.surplusWh + 1 }],
    ['the solar rose', after, before],
    [
      'the invoice corrected is itself a correction',
      { ...before, invoice: { ...firstInvoice, correctsInvoiceId: secondInvoice.id } },
      after,
    ],
  ])('the drawn sentence is not true when %s', (_, from, to) => {
    expect(compareInvoices(from, to).solarFell).toBeUndefined();
  });
});
