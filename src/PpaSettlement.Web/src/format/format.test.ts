import { afterEach, describe, expect, test, vi } from 'vitest';
import { formats } from './format';

// Every expected string is typed by hand. In Japanese the yen sign is the full-width ￥ (U+FFE5).
const { en, ja } = formats;

afterEach(() => {
  vi.unstubAllEnvs();
});

describe('the formats, in English and in Japanese', () => {
  test('a count groups its thousands', () => {
    expect(en.count(1440)).toBe('1,440');
    expect(ja.count(1440)).toBe('1,440');
  });

  test('an amount before rounding has 2 decimals and no unit', () => {
    expect(en.exact(5441.432)).toBe('5,441.43');
    expect(ja.exact(5441.432)).toBe('5,441.43');
    expect(en.exact(1000)).toBe('1,000.00');
    expect(ja.exact(1000)).toBe('1,000.00');
  });

  test('yen has no decimals', () => {
    expect(en.yen(50905)).toBe('¥50,905');
    expect(ja.yen(50905)).toBe('￥50,905');
    expect(en.yen(0)).toBe('¥0');
    expect(ja.yen(0)).toBe('￥0');
  });

  test('a change in yen has its sign, a true minus, and none on 0', () => {
    expect(en.yenChange(-6)).toBe('\u2212¥6');
    expect(ja.yenChange(-6)).toBe('\u2212￥6');
    expect(en.yenChange(1200)).toBe('+¥1,200');
    expect(ja.yenChange(1200)).toBe('+￥1,200');
    expect(en.yenChange(0)).toBe('¥0');
    expect(ja.yenChange(0)).toBe('￥0');
  });

  test('a unit price has at least 2 decimals, and up to the 4 it can hold', () => {
    expect(en.unitPrice(18.405)).toBe('¥18.405');
    expect(ja.unitPrice(18.405)).toBe('￥18.405');
    expect(en.unitPrice(18.4055)).toBe('¥18.4055');
    expect(ja.unitPrice(18.4055)).toBe('￥18.4055');
    expect(en.unitPrice(18.4)).toBe('¥18.40');
    expect(ja.unitPrice(18.4)).toBe('￥18.40');
    expect(en.unitPrice(24.85)).toBe('¥24.85');
    expect(ja.unitPrice(24.85)).toBe('￥24.85');
  });

  test('whole Wh show as kWh with 3 decimals', () => {
    expect(en.kwh(295730)).toBe('295.730');
    expect(ja.kwh(295730)).toBe('295.730');
    expect(en.kwh(1560000)).toBe('1,560.000');
    expect(ja.kwh(1560000)).toBe('1,560.000');
    expect(en.kwh(1)).toBe('0.001');
    expect(ja.kwh(1)).toBe('0.001');
  });

  test('a tax rate in whole percent shows as that percent', () => {
    expect(en.taxRate(10)).toBe('10%');
    expect(ja.taxRate(10)).toBe('10%');
    expect(en.taxRate(8)).toBe('8%');
    expect(ja.taxRate(8)).toBe('8%');
  });

  test('a date is written out in full', () => {
    expect(en.date('2026-12-19')).toBe('December 19, 2026');
    expect(ja.date('2026-12-19')).toBe('2026年12月19日');
  });

  test('a billing month shows as a month and its year', () => {
    expect(en.month('2026-11')).toBe('November 2026');
    expect(ja.month('2026-11')).toBe('2026年11月');
  });

  test("a month's name stands without its year", () => {
    expect(en.monthName('2026-11')).toBe('November');
    expect(ja.monthName('2026-11')).toBe('11月');
  });

  test('a billing period shows its first and last day', () => {
    // Intl puts a thin space (U+2009) on each side of the English range's dash.
    expect(en.period('2026-11-01', '2026-11-30')).toBe('November 1\u2009–\u200930, 2026');
    expect(ja.period('2026-11-01', '2026-11-30')).toBe('2026年11月1日～2026年11月30日');
  });

  test('an instant shows as its date and time in Japan, on either side of the UTC date', () => {
    expect(en.jstTime('2026-12-19T14:05:00Z')).toBe('December 19, 2026 at 23:05');
    expect(ja.jstTime('2026-12-19T14:05:00Z')).toBe('2026年12月19日 23:05');
    expect(en.jstTime('2026-12-19T15:30:00Z')).toBe('December 20, 2026 at 00:30');
    expect(ja.jstTime('2026-12-19T15:30:00Z')).toBe('2026年12月20日 00:30');
  });

  test('a date, a month and a period keep their days for a reader west of UTC', () => {
    vi.stubEnv('TZ', 'America/Los_Angeles');
    // The zone is in effect: midnight UTC is still the day before there.
    expect(new Date('2026-12-01').getDate()).toBe(30);

    expect(en.date('2026-12-01')).toBe('December 1, 2026');
    expect(ja.date('2026-12-01')).toBe('2026年12月1日');
    expect(en.month('2026-11')).toBe('November 2026');
    expect(ja.month('2026-11')).toBe('2026年11月');
    expect(en.period('2026-11-01', '2026-11-30')).toBe('November 1\u2009–\u200930, 2026');
    expect(ja.period('2026-11-01', '2026-11-30')).toBe('2026年11月1日～2026年11月30日');
  });
});
