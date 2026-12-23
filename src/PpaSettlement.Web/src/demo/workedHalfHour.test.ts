import { describe, expect, test } from 'vitest';
import { payloads } from '../i18n';
import { share, sharedByDemand, sharedByPercent, workedHalfHour } from './workedHalfHour';

// Every expected figure is worked out by hand: SPEC.md section 9.1's table, and its half-hour under 9.2's ratios.

const column = <T, K extends keyof T>(rows: readonly T[], key: K) => rows.map((row) => row[key]);

describe('the worked half-hour', () => {
  test("is the specification's: 1,000 Wh for sites that use 400, 700 and 200", () => {
    expect(workedHalfHour.generationWh).toBe(1000);
    expect(column(workedHalfHour.sites, 'consumptionWh')).toEqual([400, 700, 200]);
  });

  test('by demand, is cut to 307, 538 and 153, and the 2 Wh left go to the largest remainders', () => {
    const { sites, surplusWh } = sharedByDemand;
    // 400,000, 700,000 and 200,000 over 1,300.
    expect(sites.map(({ exactWh }) => exactWh.toFixed(2))).toEqual(['307.69', '538.46', '153.85']);
    expect(column(sites, 'wholeWh')).toEqual([307, 538, 153]);
    expect(column(sites, 'leftoverWh')).toEqual([1, 0, 1]);
    expect(column(sites, 'solarWh')).toEqual([308, 538, 154]);
    expect(column(sites, 'topUpWh')).toEqual([92, 162, 46]);
    expect(surplusWh).toBe(0);
    expect(308 + 538 + 154 + surplusWh).toBe(1000);
  });

  test('by 50, 30 and 20 percent, leaves site 1 100 Wh it cannot use, which site 2 does not get', () => {
    const { sites, surplusWh } = sharedByPercent;
    expect(column(sites, 'exactWh')).toEqual([500, 300, 200]);
    expect(column(sites, 'solarWh')).toEqual([400, 300, 200]);
    expect(column(sites, 'unusedWh')).toEqual([100, 0, 0]);
    expect(column(sites, 'topUpWh')).toEqual([0, 400, 0]);
    expect(surplusWh).toBe(100);
    expect(400 + 300 + 200 + surplusWh).toBe(1000);
  });

  test.each(['en', 'ja'] as const)("the percentages are the ones the page's %s heading names", (language) => {
    const named = payloads[language]['how.fixed.heading'].match(/\d+/g)!.map(Number);
    expect(named).toEqual(column(workedHalfHour.sites, 'fixedPercent'));
  });

  test("also gives the specification's other two half-hours by demand: a tie, and a surplus", () => {
    const by = (generationWh: number, consumptions: number[]) =>
      share(
        generationWh,
        consumptions.map((wh, index) => ({ code: `S0${index + 1}`, consumptionWh: wh, weight: wh })),
      );
    expect(column(by(1000, [500, 500, 500]).sites, 'solarWh')).toEqual([334, 333, 333]);
    const surplus = by(1500, [400, 700, 200]);
    expect(column(surplus.sites, 'solarWh')).toEqual([400, 700, 200]);
    expect(surplus.surplusWh).toBe(200);
  });
});
