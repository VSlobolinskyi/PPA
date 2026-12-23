import type { CSSProperties } from 'react';
import { useTranslation } from 'react-i18next';
import { ChartTable } from '../chart/ChartTable';
import { usePlotMark } from '../chart/usePlotMark';
import { useFormats } from '../format/useFormats';
import { kwhUnit } from '../shell/constants';
import { energyParts } from './energy';
import { billingMonth, dateOf, dayCount, halfHoursInDay, halfHoursOfDay, totalsOf } from './month';

const days = Array.from({ length: dayCount }, (_, index) => {
  const halfHours = halfHoursOfDay(index + 1);
  return { day: index + 1, halfHours, totals: totalsOf(halfHours) };
});

/** How far a key moves the marked day. The days run down the grid, so the arrow down goes to the next. */
const steps: Record<string, number> = {
  ArrowDown: 1,
  ArrowRight: 1,
  ArrowUp: -1,
  ArrowLeft: -1,
  PageDown: 7,
  PageUp: -7,
  Home: -Infinity,
  End: Infinity,
};

/** The days and the hours the axes name. A phone has room for every other hour. */
const namedDays = [1, 10, 20, dayCount];
const namedHours = [0, 4, 8, 12, 16, 20, 24];

/** How much blue a square has, in percent: none without solar, else from a faint blue to the full one. */
export function blueOf(share: number): number {
  return share === 0 ? 0 : 12 + 88 * share;
}

const blue = (percent: number) => ({ '--blue': `${percent}%` }) as CSSProperties;

/** The scale's steps: no solar, then a trace of it to all of the demand. */
const scale = [0, 12, 34, 56, 78, 100];

/**
 * The month as a grid, a day to a line and a half-hour to a square, bluer the more of the sites' use solar covered.
 *
 * The grid is one stop of the keyboard, a slider over the days: the arrows, Page Up, Page Down, Home and End move the
 * mark, and a pointer marks the day under it. The marked day's totals stand in a readout, and a screen reader hears them
 * as the slider's value. A table under the grid holds every day's.
 */
export function MonthGrid() {
  const { t } = useTranslation();
  const format = useFormats();
  const { marked, shown, handlers } = usePlotMark({ count: days.length, start: 0, steps, along: 'y' });

  const month = format.monthName(billingMonth);
  const { day, totals } = days[marked]!;
  const energy = (wh: number) => `${format.kwh(wh)} ${kwhUnit}`;
  const dayTotals = t('how.month.dayTotals', {
    date: format.date(dateOf(day)),
    solar: energy(totals.solarUsedWh),
    topUp: energy(totals.topUpWh),
    surplus: energy(totals.surplusWh),
  });

  return (
    <div className="month-grid">
      <div className="month-grid__plot">
        <div className="month-grid__days" aria-hidden="true">
          {namedDays.map((named) => (
            <span key={named} style={{ top: `${((named - 0.5) / days.length) * 100}%` }}>
              {named}
            </span>
          ))}
        </div>
        <div
          className="month-grid__area"
          role="slider"
          tabIndex={0}
          aria-label={t('how.month.chart', { month })}
          aria-orientation="vertical"
          aria-valuemin={1}
          aria-valuemax={days.length}
          aria-valuenow={day}
          aria-valuetext={dayTotals}
          {...handlers}
        >
          <svg viewBox={`0 0 ${halfHoursInDay} ${days.length}`} preserveAspectRatio="none" aria-hidden="true">
            {days.map(({ day: line, halfHours }) =>
              halfHours.map(({ start, solarUsedWh, consumptionWh }, slot) => (
                <rect
                  key={`${line} ${start}`}
                  className="month-grid__square"
                  x={slot}
                  y={line - 1}
                  width={1}
                  height={1}
                  style={blue(blueOf(solarUsedWh / consumptionWh))}
                />
              )),
            )}
          </svg>
          {shown && (
            <>
              <div
                className="month-grid__marked"
                style={{ top: `${(marked / days.length) * 100}%`, height: `${100 / days.length}%` }}
              />
              <p className="chart-readout month-grid__readout" aria-hidden="true">
                {dayTotals}
              </p>
            </>
          )}
        </div>
        <div className="month-grid__hours" aria-hidden="true">
          {namedHours.map((hour) => (
            <span key={hour} style={{ left: `${(hour / 24) * 100}%` }}>
              {`${String(hour).padStart(2, '0')}:00`}
            </span>
          ))}
        </div>
      </div>

      <p className="month-grid__scale">
        <span>{t('how.month.none')}</span>
        <span className="month-grid__steps" aria-hidden="true">
          {scale.map((percent) => (
            <span key={percent} className="month-grid__step" style={blue(percent)} />
          ))}
        </span>
        <span>{t('how.month.all')}</span>
      </p>

      <ChartTable
        caption={t('how.month.table', { month })}
        columns={[t('column.day'), ...energyParts.map(({ name }) => t(name))]}
        rows={days.map((each) => ({
          name: String(each.day),
          figures: energyParts.map(({ wh }) => format.kwh(wh(each.totals))),
        }))}
      />
    </div>
  );
}
