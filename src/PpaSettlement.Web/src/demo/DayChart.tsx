import { useEffect, useId, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useFormats } from '../format/useFormats';
import { kwhUnit } from '../shell/constants';
import { EnergyLegend, energyParts } from './energy';
import type { HalfHour } from './month';

/** How far a key moves the marked half-hour. */
const steps: Record<string, number> = {
  ArrowRight: 1,
  ArrowUp: 1,
  ArrowLeft: -1,
  ArrowDown: -1,
  PageUp: 4,
  PageDown: -4,
  Home: -Infinity,
  End: Infinity,
};

/** The hours the horizontal axis names. */
const hours = [0, 6, 12, 18, 24];

export interface DayChartProps {
  /** The day, `yyyy-MM-dd`. */
  date: string;
  /** Its half-hours, from midnight. */
  halfHours: readonly HalfHour[];
}

/**
 * One day's energy by half-hour, stacked: the solar the sites used, what the retailer topped up and the surplus.
 *
 * The plot is one stop of the keyboard, a slider over the half-hours: the arrows, Page Up, Page Down, Home and End move
 * the mark, and a pointer marks the half-hour under it. The marked one's figures stand in a readout, and a screen
 * reader hears them as the slider's value. A table under the chart holds every figure.
 */
export function DayChart({ date, halfHours }: DayChartProps) {
  const { t } = useTranslation();
  const format = useFormats();
  const id = useId();
  const [marked, setMarked] = useState(Math.floor(halfHours.length / 2));
  const [pointed, setPointed] = useState(false);
  const [focused, setFocused] = useState(false);
  const [dismissed, setDismissed] = useState(false);
  const shown = (pointed || focused) && !dismissed;

  // Escape puts the readout away wherever the focus is, since a pointer opens it with no focus on the chart.
  useEffect(() => {
    if (!shown) {
      return;
    }
    const onKeyDown = (event: globalThis.KeyboardEvent) => {
      if (event.key === 'Escape') {
        setDismissed(true);
      }
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [shown]);

  const last = halfHours.length - 1;
  const mark = (index: number) => {
    setMarked(Math.min(last, Math.max(0, index)));
    setDismissed(false);
  };

  const onKeyDown = (event: KeyboardEvent) => {
    const step = steps[event.key];
    if (step !== undefined && !event.ctrlKey && !event.altKey && !event.metaKey) {
      event.preventDefault();
      mark(marked + step);
    }
  };

  /** Marks the half-hour under the pointer, at any height of the plot: a bar alone is too thin to aim at. */
  const onPointer = (event: PointerEvent<HTMLElement>) => {
    const { left, width } = event.currentTarget.getBoundingClientRect();
    const index = Math.min(last, Math.max(0, Math.floor(((event.clientX - left) / width) * halfHours.length)));
    setPointed(true);
    // A pointer that stays on the half-hour it has leaves a dismissed readout away.
    if (index !== marked || event.type === 'pointerdown') {
      mark(index);
    }
  };

  const current = halfHours[marked]!;
  const energy = (wh: number) => `${format.kwh(wh)} ${kwhUnit}`;
  const topKwh = Math.ceil(Math.max(...halfHours.map((h) => Math.max(h.generationWh, h.consumptionWh))) / 1000);
  const levels = Array.from({ length: topKwh + 1 }, (_, level) => level);
  const markedPercent = ((marked + 0.5) / halfHours.length) * 100;

  return (
    <div className="day-chart">
      <div className="day-chart__plot">
        <div className="day-chart__levels" aria-hidden="true">
          <span className="day-chart__unit">{kwhUnit}</span>
          {levels.map((level) => (
            <span key={level} style={{ bottom: `${(level / topKwh) * 100}%` }}>
              {level}
            </span>
          ))}
        </div>
        <div
          className="day-chart__area"
          role="slider"
          tabIndex={0}
          aria-label={t('home.chart.label')}
          aria-valuemin={0}
          aria-valuemax={last}
          aria-valuenow={marked}
          aria-valuetext={[
            current.start,
            ...energyParts.map(({ name, wh }) => `${t(name)} ${energy(wh(current))}`),
          ].join(', ')}
          onKeyDown={onKeyDown}
          onPointerMove={onPointer}
          onPointerDown={onPointer}
          onPointerLeave={() => {
            setPointed(false);
            setDismissed(false);
          }}
          onFocus={() => setFocused(true)}
          onBlur={() => {
            setFocused(false);
            setDismissed(false);
          }}
        >
          <svg viewBox={`0 0 ${halfHours.length} ${topKwh * 1000}`} preserveAspectRatio="none" aria-hidden="true">
            {levels.map((level) => (
              <line key={level} x1={0} x2={halfHours.length} y1={level * 1000} y2={level * 1000} />
            ))}
            {halfHours.map((halfHour, index) => (
              <g key={halfHour.start} className={shown && index !== marked ? 'day-chart__faded' : undefined}>
                <Stack halfHour={halfHour} x={index} floor={topKwh * 1000} />
              </g>
            ))}
          </svg>
          {shown && (
            // Its own share of its width to the left of the mark: at either end of the day it still lies on the chart.
            <div
              className="day-chart__readout"
              aria-hidden="true"
              style={{ left: `${markedPercent}%`, transform: `translateX(-${markedPercent}%)` }}
            >
              <p className="day-chart__time">{current.start}</p>
              <ul>
                {energyParts.map(({ kind, name, wh }) => (
                  <li key={kind}>
                    <span className={`day-chart__key energy--${kind}`} />
                    <strong>{energy(wh(current))}</strong>
                    <span>{t(name)}</span>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>
        <div className="day-chart__hours" aria-hidden="true">
          {hours.map((hour) => (
            <span key={hour} style={{ left: `${(hour / 24) * 100}%` }}>
              {`${String(hour).padStart(2, '0')}:00`}
            </span>
          ))}
        </div>
      </div>

      <EnergyLegend />

      <details className="day-chart__table">
        <summary>{t('chart.asTable')}</summary>
        <div className="day-chart__scroll" role="region" aria-labelledby={`${id}-table`} tabIndex={0}>
          <table>
            <caption id={`${id}-table`}>{t('home.chart.table', { date: format.date(date) })}</caption>
            <thead className="site__phrases">
              <tr>
                <th scope="col">{t('column.halfHour')}</th>
                {energyParts.map(({ kind, name }) => (
                  <th key={kind} scope="col">
                    {t(name)}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {halfHours.map((halfHour) => (
                <tr key={halfHour.start}>
                  <th scope="row">{halfHour.start}</th>
                  {energyParts.map(({ kind, wh }) => (
                    <td key={kind}>{format.kwh(wh(halfHour))}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </details>
    </div>
  );
}

/** One half-hour's bar: its energies on top of one another from the baseline, one of nothing not drawn. */
function Stack({ halfHour, x, floor }: { halfHour: HalfHour; x: number; floor: number }) {
  const drawn = energyParts.map(({ kind, wh }) => ({ kind, wh: wh(halfHour) })).filter(({ wh }) => wh > 0);
  return drawn.map(({ kind, wh }, index) => {
    const below = drawn.slice(0, index).reduce((sum, part) => sum + part.wh, 0);
    return (
      <rect
        key={kind}
        className={`day-chart__part energy--${kind}`}
        x={x}
        y={floor - below - wh}
        width={1}
        height={wh}
      />
    );
  });
}
