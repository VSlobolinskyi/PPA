import { act, cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import i18n from '../i18n';
import { showTestText } from '../test/page';
import { DayChart } from './DayChart';
import file from './demo-month.json';
import { halfHoursOfDay } from './month';

const day = 15;
/** The file's rows of the day: what the plant made, what the sites used and the solar they were given, in Wh. */
const rows = file.halfHours.slice((day - 1) * 48, day * 48) as [number, number, number][];
const noon = 24;

/** A row's three energies as the chart stacks them, in Wh: solar used, topped up, surplus. */
const energies = ([generation, consumption, solar]: [number, number, number]) => [
  solar,
  consumption - solar,
  generation - solar,
];
const kwh = (wh: number) => (wh / 1000).toFixed(3);
const valueText = (start: string, row: [number, number, number]) => {
  const [solar, topUp, surplus] = energies(row).map(kwh);
  return `${start}, energy.solarUsed ${solar} kWh, energy.toppedUp ${topUp} kWh, run.surplus ${surplus} kWh`;
};

beforeEach(async () => {
  await showTestText();
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

const show = () => render(<DayChart date="2026-11-15" halfHours={halfHoursOfDay(day)} />);
const slider = () => screen.getByRole('slider', { name: 'home.chart.label' });
const readout = (container: HTMLElement) => container.querySelector('.day-chart__readout');

describe("a day's chart", () => {
  test("stacks each half-hour's energies to the file's figures, from the baseline up", () => {
    const { container } = show();
    const bars = [...container.querySelectorAll('svg g')];
    expect(bars).toHaveLength(48);

    const floor = Number(container.querySelector('svg')!.getAttribute('viewBox')!.split(' ')[3]);
    for (const [index, bar] of bars.entries()) {
      let top = floor;
      const drawn = energies(rows[index]!).flatMap((wh, part) => (wh > 0 ? [{ wh, part }] : []));
      const parts = [...bar.querySelectorAll('rect')];
      expect(parts).toHaveLength(drawn.length);
      for (const [order, { wh, part }] of drawn.entries()) {
        const rect = parts[order]!;
        top -= wh;
        expect(rect.classList).toContain(['energy--solar', 'energy--top-up', 'energy--surplus'][part]);
        expect(Number(rect.getAttribute('x'))).toBe(index);
        expect(Number(rect.getAttribute('height'))).toBe(wh);
        expect(Number(rect.getAttribute('y'))).toBe(top);
      }
    }
    // Noon has solar and a surplus, and nothing topped up.
    expect(bars[noon]!.querySelectorAll('rect')).toHaveLength(2);
  });

  test('is one stop of the keyboard, whose arrows, pages and ends move the half-hour it reads out', async () => {
    const { container } = show();
    expect(readout(container)).toBeNull();
    expect(slider().getAttribute('aria-valuetext')).toBe(valueText('12:00', rows[noon]!));

    await userEvent.tab();
    expect(document.activeElement).toBe(slider());
    expect(readout(container)!.textContent).toContain('12:00');

    for (const [key, index, start] of [
      ['{ArrowRight}', 25, '12:30'],
      ['{ArrowLeft}', 24, '12:00'],
      ['{PageDown}', 20, '10:00'],
      ['{PageUp}', 24, '12:00'],
      ['{Home}', 0, '00:00'],
      ['{ArrowLeft}', 0, '00:00'],
      ['{End}', 47, '23:30'],
      ['{ArrowUp}', 47, '23:30'],
    ] as const) {
      await userEvent.keyboard(key);
      expect(slider().getAttribute('aria-valuenow'), key).toBe(String(index));
      expect(slider().getAttribute('aria-valuetext'), key).toBe(valueText(start, rows[index]!));
    }

    await userEvent.tab();
    expect(readout(container)).toBeNull();
  });

  test('shows the half-hour under the pointer, until Escape or the pointer leaves', () => {
    const { container } = show();
    vi.spyOn(slider(), 'getBoundingClientRect').mockReturnValue(new DOMRect(100, 0, 480, 200));

    // jsdom's PointerEvent keeps the position of the mouse event it extends.
    fireEvent.pointerMove(slider(), { clientX: 100 + 14 * 10 + 5 });
    expect(slider().getAttribute('aria-valuenow')).toBe('14');
    const [solar, topUp, surplus] = energies(rows[14]!).map(kwh);
    expect(readout(container)!.textContent).toBe(
      `07:00${solar} kWhenergy.solarUsed${topUp} kWhenergy.toppedUp${surplus} kWhrun.surplus`,
    );

    fireEvent.keyDown(document.body, { key: 'Escape' });
    expect(readout(container)).toBeNull();
    fireEvent.pointerMove(slider(), { clientX: 100 + 15 * 10 + 5 });
    expect(readout(container)!.textContent).toContain('07:30');

    fireEvent.pointerLeave(slider());
    expect(readout(container)).toBeNull();
  });

  test('has a legend, and a table of every figure that a screen reader reaches', async () => {
    const { container } = show();
    const legend = container.querySelector('.energy-legend')!;
    expect([...legend.querySelectorAll('li')].map((item) => item.textContent)).toEqual([
      'energy.solarUsed',
      'energy.toppedUp',
      'run.surplus',
    ]);

    await userEvent.click(screen.getByText('chart.asTable'));
    const table = screen.getByRole('table', { name: 'home.chart.table November 15, 2026' });
    const [head, ...body] = within(table).getAllByRole('row');
    expect(within(head!).getAllByRole('columnheader').map((cell) => cell.textContent)).toEqual([
      'column.halfHour',
      'energy.solarUsed',
      'energy.toppedUp',
      'run.surplus',
    ]);
    expect(body).toHaveLength(48);
    for (const [index, row] of body.entries()) {
      expect(within(row).getAllByRole('cell').map((cell) => cell.textContent)).toEqual(
        energies(rows[index]!).map(kwh),
      );
    }
    expect(within(body[noon]!).getByRole('rowheader').textContent).toBe('12:00');
  });

  test('is named and read out in the language on screen', async () => {
    show();
    await act(async () => {
      await i18n.changeLanguage('ja');
    });
    const chart = screen.getByRole('slider', { name: 'home.chart.label (ja)' });
    expect(chart.getAttribute('aria-valuetext')).toContain('energy.solarUsed (ja) ');
  });
});
