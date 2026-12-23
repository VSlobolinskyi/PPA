import { describe, expect, test } from 'vitest';
import file from './demo-month.json';
import {
  billingMonth,
  byDemand,
  byFixedShares,
  correctionYen,
  dateOf,
  halfHourOf,
  halfHours,
  halfHoursOfDay,
  linesOf,
  numberAtEnd,
  readingCount,
  taxByLine,
  taxLostByLine,
  totalsOf,
} from './month';

const sumOf = (values: number[]) => values.reduce((sum, value) => sum + value, 0);

describe('the demo month', () => {
  test('has every half-hour of November, and a reading of each for the plant and three sites', () => {
    expect(billingMonth).toBe('2026-11');
    expect(halfHours).toHaveLength(30 * 48);
    expect(readingCount).toBe(30 * 48 * 4);
  });

  test("a day's half-hours are the file's rows of that day, from midnight", () => {
    const day = halfHoursOfDay(15);
    expect(dateOf(15)).toBe('2026-11-15');
    expect(dateOf(1)).toBe('2026-11-01');
    expect(day).toHaveLength(48);
    expect([0, 1, 24, 47].map((slot) => day[slot]!.start)).toEqual(['00:00', '00:30', '12:00', '23:30']);

    const [generation = 0, consumption = 0, solarUsed = 0] = file.halfHours[14 * 48 + 24]!;
    expect(day[24]).toEqual({
      start: '12:00',
      generationWh: generation,
      consumptionWh: consumption,
      solarUsedWh: solarUsed,
      topUpWh: consumption - solarUsed,
      surplusWh: generation - solarUsed,
    });
  });

  test("the half-hours add up to the sites' totals and the surplus", () => {
    const { sites, surplusWh } = file['tenant-a'];
    const solarUsedWh = sumOf(sites.map((site) => site.ppaWh));
    expect(totalsOf(halfHours)).toEqual({
      generationWh: solarUsedWh + surplusWh,
      consumptionWh: sumOf(sites.map((site) => site.consumptionWh)),
      solarUsedWh,
      topUpWh: sumOf(sites.map((site) => site.topUpWh)),
      surplusWh,
    });
  });

  test('both contracts share the output of the same plant', () => {
    const madeWh = ({ sites, surplusWh }: { sites: { ppaWh: number }[]; surplusWh: number }) =>
      sumOf(sites.map((site) => site.ppaWh)) + surplusWh;
    expect(madeWh(byFixedShares)).toBe(madeWh(byDemand));
  });

  test("tax by line comes out 1 yen under the invoice's, and the correction took 6 yen off its total", () => {
    // 544 + 893 + 901 + 1,483 + 305 + 500, against 4,627 on the total.
    expect(taxByLine(byDemand.invoice.lines, 10)).toBe(4626);
    expect(taxLostByLine).toBe(1);
    expect(correctionYen).toBe(6);
  });

  test('a number is read from the end of a code', () => {
    expect(byDemand.sites.map(({ code }) => numberAtEnd(code))).toEqual([1, 2, 3]);
    expect(numberAtEnd(byDemand.invoice.number)).toBe(2);
    expect(numberAtEnd(byDemand.invoice.corrects.number)).toBe(1);
    expect(() => numberAtEnd('S')).toThrow('no number');
  });

  test.each([{ row: [1, 2] }, { row: [1, 2, 3, 4] }, { row: [1000, 1300, 1100] }, { row: [1000, 700, 800] }])(
    'refuses the half-hour $row',
    ({ row }) => {
      expect(() => halfHourOf(row, 7)).toThrow('half-hour 7');
    },
  );

  test('refuses a line of a kind it does not know', () => {
    const line = file['tenant-a'].invoice.lines[0]!;
    expect(linesOf([line])).toEqual([line]);
    expect(() => linesOf([line, { ...line, kind: 'Levy' }])).toThrow('line 1');
  });
});
