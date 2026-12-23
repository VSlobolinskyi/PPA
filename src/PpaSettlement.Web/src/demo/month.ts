import { isNumber, isObject, isOneOf, isText, type Check } from '../api/shape';
import file from './demo-month.json';

/**
 * The demo month, as the seed job writes it to `demo-month.json`: what the site's own pages show of the demo without
 * asking the API. Every figure of the demo on those pages is read or worked out here, and none is typed. Energy is in
 * whole Wh and money in whole yen, as in the API's answers.
 */

export type DemoLineKind = 'Ppa' | 'TopUp';

/** One line of the month's current invoice. */
export interface DemoLine {
  siteCode: string;
  kind: DemoLineKind;
  energyWh: number;
  unitPriceYenPerKwh: number;
  amountYen: number;
}

/** What the plant made and the sites used, over one half-hour or several. */
export interface Energies {
  /** What the plant made: the solar used and the surplus. */
  generationWh: number;
  /** What the sites used: the solar used and the top-up. */
  consumptionWh: number;
  solarUsedWh: number;
  topUpWh: number;
  surplusWh: number;
}

/** One half-hour of the month, over the customer's three sites. */
export interface HalfHour extends Energies {
  /** Its start in Japan, `HH:mm`. */
  start: string;
}

export const halfHoursInDay = 48;

/** The half-hour of a row of the file: what the plant made, what the sites used, and the solar they were given. */
export function halfHourOf(row: readonly number[], index: number): HalfHour {
  const [generationWh, consumptionWh, solarUsedWh] = row;
  if (
    row.length !== 3 ||
    generationWh === undefined ||
    consumptionWh === undefined ||
    solarUsedWh === undefined ||
    solarUsedWh > Math.min(generationWh, consumptionWh)
  ) {
    throw new Error(`demo-month.json: half-hour ${index} is not an output, a consumption and a share within both`);
  }
  const slot = index % halfHoursInDay;
  const hour = String(Math.floor(slot / 2)).padStart(2, '0');
  return {
    start: `${hour}:${slot % 2 === 0 ? '00' : '30'}`,
    generationWh,
    consumptionWh,
    solarUsedWh,
    topUpWh: consumptionWh - solarUsedWh,
    surplusWh: generationWh - solarUsedWh,
  };
}

const isDemoLine: Check<DemoLine> = isObject<DemoLine>({
  siteCode: isText,
  kind: isOneOf('Ppa', 'TopUp'),
  energyWh: isNumber,
  unitPriceYenPerKwh: isNumber,
  amountYen: isNumber,
});

/** The invoice's lines, checked: the type of a JSON file says of a line's kind only that it is text. */
export function linesOf(lines: readonly unknown[]): DemoLine[] {
  return lines.map((line, index) => {
    if (!isDemoLine(line)) {
      throw new Error(`demo-month.json: line ${index} of the invoice is not one`);
    }
    return line;
  });
}

/** The month, `yyyy-MM`. */
export const billingMonth = file.billingMonth;

/** The month of the customer whose contract shares by demand, with its current invoice. */
export const byDemand = {
  /** Whose customer it is, as the demo's paths name the retailer. */
  tenant: 'tenant-a',
  ...file['tenant-a'],
  invoice: { ...file['tenant-a'].invoice, lines: linesOf(file['tenant-a'].invoice.lines) },
};

/** The same month under the other retailer's contract, which shares by fixed percentages. */
export const byFixedShares = file['tenant-b'];

/** Every half-hour of the month, in order, for the customer of `byDemand`. */
export const halfHours: readonly HalfHour[] = file.halfHours.map(halfHourOf);

/** The meter readings behind the month's invoice: in each half-hour one of the plant, and one of each site. */
export const readingCount = halfHours.length * (1 + byDemand.sites.length);

/** The half-hours of one day of the month, from midnight; the month's first day is 1. */
export function halfHoursOfDay(day: number): readonly HalfHour[] {
  return halfHours.slice((day - 1) * halfHoursInDay, day * halfHoursInDay);
}

/** How many days the month has. */
export const dayCount = halfHours.length / halfHoursInDay;

/** One day of the month as a date, `yyyy-MM-dd`. */
export function dateOf(day: number): string {
  return `${billingMonth}-${String(day).padStart(2, '0')}`;
}

/** Half-hours added up: a day's, or the month's. */
export function totalsOf(some: readonly HalfHour[]): Energies {
  const sum = (field: keyof Energies) => some.reduce((total, halfHour) => total + halfHour[field], 0);
  return {
    generationWh: sum('generationWh'),
    consumptionWh: sum('consumptionWh'),
    solarUsedWh: sum('solarUsedWh'),
    topUpWh: sum('topUpWh'),
    surplusWh: sum('surplusWh'),
  };
}

/** The number at the end of a site's code or an invoice's number: 1 of `S01`, 2 of `tenant-a-202611-C01-2`. */
export function numberAtEnd(code: string): number {
  const digits = /\d+$/.exec(code);
  if (!digits) {
    throw new Error(`no number at the end of ${code}`);
  }
  return Number(digits[0]);
}

/** Consumption tax worked out on each line and rounded down each time: what the service never does (SPEC.md rule M2). */
export function taxByLine(lines: readonly Pick<DemoLine, 'amountYen'>[], taxRatePercent: number): number {
  return lines.reduce((tax, { amountYen }) => tax + Math.floor((amountYen * taxRatePercent) / 100), 0);
}

/** How much less the tax on the month's invoice would be, worked out line by line. */
export const taxLostByLine =
  byDemand.invoice.taxYen - taxByLine(byDemand.invoice.lines, byDemand.invoice.taxRatePercent);

/** How much the correction took off the month's total. */
export const correctionYen = byDemand.invoice.corrects.totalYen - byDemand.invoice.totalYen;
