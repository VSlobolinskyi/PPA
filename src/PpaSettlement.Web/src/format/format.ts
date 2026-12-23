import type { Language } from '../i18n';

/** The page's figures and dates as one language writes them. Every value comes as the API answers it. */
export interface Formats {
  /** A whole number of things, such as a month's half-hours. */
  count(value: number): string;
  /** An amount before it is rounded, in yen or in Wh, with 2 decimals and no unit. */
  exact(value: number): string;
  /** Whole yen, such as an invoice's total. */
  yen(amount: number): string;
  /** By how many whole yen something moved: with a plus or a true minus sign (U+2212), and no sign on 0. */
  yenChange(amount: number): string;
  /**
   * A price in yen for one kWh, with 2 decimals, or up to the 4 a price can hold (SPEC.md section 2): never rounded, so
   * a reader can work out a line's amount from it (rule M1).
   */
  unitPrice(yenPerKwh: number): string;
  /** Whole Wh as kWh with 3 decimals, so no Wh is lost; the unit is the page's own text. */
  kwh(wh: number): string;
  /** A tax rate given as a whole number of percent: 10 is 10%. */
  taxRate(percent: number): string;
  /** A calendar date written `yyyy-MM-dd`. */
  date(date: string): string;
  /** A billing month written `yyyy-MM`. */
  month(month: string): string;
  /** A billing month's name alone, without its year. */
  monthName(month: string): string;
  /** The days from one `yyyy-MM-dd` date to another, both included. */
  period(from: string, to: string): string;
  /** A UTC instant as its date and time in Japan; the label JST is the page's own text. */
  jstTime(instant: string): string;
}

const locales: Record<Language, string> = { en: 'en', ja: 'ja-JP' };

function formatsOf(language: Language): Formats {
  const locale = locales[language];
  const count = new Intl.NumberFormat(locale, { maximumFractionDigits: 0 });
  const exact = new Intl.NumberFormat(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  const yen = new Intl.NumberFormat(locale, { style: 'currency', currency: 'JPY' });
  const yenChange = new Intl.NumberFormat(locale, { style: 'currency', currency: 'JPY', signDisplay: 'exceptZero' });
  const unitPrice = new Intl.NumberFormat(locale, {
    style: 'currency',
    currency: 'JPY',
    minimumFractionDigits: 2,
    maximumFractionDigits: 4,
  });
  // A plain decimal: Intl's list of units has no kilowatt-hour.
  const kwh = new Intl.NumberFormat(locale, { minimumFractionDigits: 3, maximumFractionDigits: 3 });
  const percent = new Intl.NumberFormat(locale, { style: 'percent' });
  // A date with no time parses as midnight UTC, so it is formatted in UTC too: its day never moves with the reader's
  // own time zone.
  const date = new Intl.DateTimeFormat(locale, { dateStyle: 'long', timeZone: 'UTC' });
  const month = new Intl.DateTimeFormat(locale, { year: 'numeric', month: 'long', timeZone: 'UTC' });
  const monthName = new Intl.DateTimeFormat(locale, { month: 'long', timeZone: 'UTC' });
  // Field by field, not `timeStyle`, whose Japanese form drops the hour's leading zero (0:30).
  const jstTime = new Intl.DateTimeFormat(locale, {
    year: 'numeric',
    month: 'long',
    day: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
    timeZone: 'Asia/Tokyo',
  });

  return {
    count: (value) => count.format(value),
    exact: (value) => exact.format(value),
    yen: (amount) => yen.format(amount),
    // Intl writes the minus sign as a hyphen.
    yenChange: (amount) => yenChange.format(amount).replace('-', '\u2212'),
    unitPrice: (yenPerKwh) => unitPrice.format(yenPerKwh),
    kwh: (wh) => kwh.format(wh / 1000),
    taxRate: (value) => percent.format(value / 100),
    date: (value) => date.format(new Date(value)),
    month: (value) => month.format(new Date(value)),
    monthName: (value) => monthName.format(new Date(value)),
    // English takes Intl's own range, which names the month and the year once. Intl's Japanese range turns the dates
    // into 2026/11/01 form, unlike every other date on the page, so there the two long dates are joined.
    period: (from, to) =>
      language === 'ja'
        ? `${date.format(new Date(from))}～${date.format(new Date(to))}`
        : date.formatRange(new Date(from), new Date(to)),
    jstTime: (instant) => jstTime.format(new Date(instant)),
  };
}

/** Each language's formats, made once. */
export const formats: Record<Language, Formats> = { en: formatsOf('en'), ja: formatsOf('ja') };
