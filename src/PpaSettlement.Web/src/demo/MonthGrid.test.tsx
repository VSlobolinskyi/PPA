import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { showTestText } from '../test/page';
import file from './demo-month.json';
import { MonthGrid } from './MonthGrid';

/** The file's rows: what the plant made, what the sites used and the solar they were given, in Wh. */
const rows = file.halfHours as [number, number, number][];

/** A day's three totals, solar used, topped up and surplus, in kWh. */
function totals(day: number): string[] {
  const sum = [0, 0, 0];
  for (const [generation, consumption, solar] of rows.slice((day - 1) * 48, day * 48)) {
    sum[0]! += solar;
    sum[1]! += consumption - solar;
    sum[2]! += generation - solar;
  }
  return sum.map((wh) => (wh / 1000).toFixed(3));
}
const dayText = (day: number) => {
  const [solar, topUp, surplus] = totals(day);
  return `how.month.dayTotals November ${day}, 2026 ${solar} kWh ${topUp} kWh ${surplus} kWh`;
};

beforeEach(async () => {
  await showTestText();
});

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

const slider = () => screen.getByRole('slider', { name: 'how.month.chart November' });
const readout = (container: HTMLElement) => container.querySelector('.month-grid__readout');

describe("the month's grid", () => {
  test('has a square for each of the 1,440 half-hours, as blue as solar covered the use', () => {
    const { container } = render(<MonthGrid />);
    const squares = [...container.querySelectorAll<SVGRectElement>('.month-grid__square')];
    expect(squares).toHaveLength(1440);

    const blueAt = (index: number) => Number.parseFloat(squares[index]!.style.getPropertyValue('--blue'));
    for (const [index, [, consumption, solar]] of rows.entries()) {
      expect(blueAt(index), String(index)).toBeCloseTo(solar === 0 ? 0 : 12 + (88 * solar) / consumption, 6);
    }

    // The 15th at 06:30, at its line and its slot: solar covers part of the use.
    const index = 14 * 48 + 13;
    const [, consumption, solar] = rows[index]!;
    expect(solar).toBeGreaterThan(0);
    expect(solar).toBeLessThan(consumption);
    expect([squares[index]!.getAttribute('x'), squares[index]!.getAttribute('y')]).toEqual(['13', '14']);
    expect((blueAt(index) - 12) / 88).toBeCloseTo(solar / consumption, 6);
    expect(blueAt(14 * 48)).toBe(0);
    expect(blueAt(14 * 48 + 24)).toBe(100);
  });

  test("is one stop of the keyboard, whose arrows, pages and ends move the day whose totals it reads out", async () => {
    const { container } = render(<MonthGrid />);
    expect(readout(container)).toBeNull();

    await userEvent.tab();
    expect(document.activeElement).toBe(slider());
    expect(readout(container)!.textContent).toBe(dayText(1));

    for (const [key, day] of [
      ['{ArrowDown}', 2],
      ['{ArrowRight}', 3],
      ['{ArrowUp}', 2],
      ['{ArrowLeft}', 1],
      ['{ArrowLeft}', 1],
      ['{PageDown}', 8],
      ['{PageUp}', 1],
      ['{End}', 30],
      ['{ArrowDown}', 30],
      ['{Home}', 1],
    ] as const) {
      await userEvent.keyboard(key);
      expect(slider().getAttribute('aria-valuenow'), key).toBe(String(day));
      expect(slider().getAttribute('aria-valuetext'), key).toBe(dayText(day));
      expect(readout(container)!.textContent, key).toBe(dayText(day));
    }

    await userEvent.tab();
    expect(readout(container)).toBeNull();
  });

  test('shows the totals of the day under the pointer, until it leaves', () => {
    const { container } = render(<MonthGrid />);
    vi.spyOn(slider(), 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 100, 480, 300));

    fireEvent.pointerMove(slider(), { clientX: 5, clientY: 100 + 14 * 10 + 5 });
    expect(readout(container)!.textContent).toBe(dayText(15));

    fireEvent.pointerLeave(slider());
    expect(readout(container)).toBeNull();
  });

  test("has its scale's ends in words, and a table of the 30 days that a screen reader reaches", async () => {
    render(<MonthGrid />);
    expect(screen.getByText('how.month.none')).toBeTruthy();
    expect(screen.getByText('how.month.all')).toBeTruthy();

    await userEvent.click(screen.getByText('chart.asTable'));
    const table = screen.getByRole('table', { name: 'how.month.table November' });
    const [head, ...body] = within(table).getAllByRole('row');
    expect(within(head!).getAllByRole('columnheader').map((cell) => cell.textContent)).toEqual([
      'column.day',
      'energy.solarUsed',
      'energy.toppedUp',
      'run.surplus',
    ]);
    expect(body).toHaveLength(30);
    for (const [index, row] of body.entries()) {
      expect(within(row).getByRole('rowheader').textContent).toBe(String(index + 1));
      expect(within(row).getAllByRole('cell').map((cell) => cell.textContent)).toEqual(totals(index + 1));
    }
  });
});
