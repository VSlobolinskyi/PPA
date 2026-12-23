import { useTranslation } from 'react-i18next';
import { ChartTable } from '../chart/ChartTable';
import { usePlotMark } from '../chart/usePlotMark';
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
  const { marked, shown, handlers } = usePlotMark({
    count: halfHours.length,
    start: Math.floor(halfHours.length / 2),
    steps,
    along: 'x',
  });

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
          aria-valuemax={halfHours.length - 1}
          aria-valuenow={marked}
          aria-valuetext={[
            current.start,
            ...energyParts.map(({ name, wh }) => `${t(name)} ${energy(wh(current))}`),
          ].join(', ')}
          {...handlers}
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
              className="chart-readout day-chart__readout"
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

      <ChartTable
        caption={t('home.chart.table', { date: format.date(date) })}
        columns={[t('column.halfHour'), ...energyParts.map(({ name }) => t(name))]}
        rows={halfHours.map((halfHour) => ({
          name: halfHour.start,
          figures: energyParts.map(({ wh }) => format.kwh(wh(halfHour))),
        }))}
      />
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
