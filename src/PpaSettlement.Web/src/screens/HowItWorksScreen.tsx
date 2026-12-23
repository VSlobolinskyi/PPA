import { Button } from '@carbon/react';
import { ArrowRight } from '@carbon/react/icons';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { BarRows } from '../chart/BarRows';
import { ChartTable } from '../chart/ChartTable';
import { EnergyLegend } from '../demo/energy';
import {
  billingMonth,
  byDemand,
  halfHours,
  numberAtEnd,
  taxByLine,
  taxLostByLine,
  totalsOf,
  type DemoLineKind,
} from '../demo/month';
import { MonthGrid } from '../demo/MonthGrid';
import { sharedByDemand, sharedByPercent, workedHalfHour, type SharedHalfHour } from '../demo/workedHalfHour';
import { useFormats } from '../format/useFormats';
import type { Key } from '../i18n/keys';
import { correctionPath, currentInvoicePath } from '../routes/paths';
import { Band } from '../shell/Band';
import { kwhUnit, whUnit } from '../shell/constants';
import { Page } from '../shell/Page';
import { PageTable, type PageRow } from '../shell/PageTable';

const sum = (values: readonly number[]) => values.reduce((total, value) => total + value, 0);

/** Stands where a site is given none of the leftover Wh. */
const nothing = '–';

/**
 * The numbers from a meter to an invoice, in six steps: one half-hour shared out in both retailers' ways, the month of
 * them, then its invoice, priced, taxed and issued. A reader can work each figure out from the ones before it. It sends
 * no request: the half-hour is the specification's worked example, and the rest comes from the demo month's file.
 */
export function HowItWorksScreen() {
  const { t } = useTranslation();
  const format = useFormats();
  const halfHourCount = format.count(halfHours.length);

  return (
    <Page bands>
      <Band className="how__top">
        <p className="site__kicker">{t('shell.nav.how')}</p>
        <h1 className="site__title">{t('how.title')}</h1>
        <p className="site__lead">{t('how.lead')}</p>
      </Band>

      <Band>
        <ol className="how__steps">
          <MeterStep />
          <DemandStep />
          <PercentStep />
          <Step
            number={4}
            title={t('how.month.title', { halfHours: halfHourCount })}
            body={t('how.month.body', { month: format.monthName(billingMonth), halfHours: halfHourCount })}
          >
            <MonthGrid />
            <MonthFigures />
          </Step>
          <PriceStep />
          <Step number={6} title={t('how.approve.title')} body={t('how.approve.body')}>
            <div className="site__actions how__actions">
              <Button
                as={Link}
                to={currentInvoicePath(byDemand.tenant, byDemand.customerId, billingMonth)}
                renderIcon={ArrowRight}
              >
                {t('how.approve.open')}
              </Button>
              <Button as={Link} to={correctionPath(byDemand.tenant, byDemand.customerId, billingMonth)} kind="tertiary">
                {t('how.approve.corrected')}
              </Button>
            </div>
          </Step>
        </ol>
      </Band>
    </Page>
  );
}

interface StepProps {
  number: number;
  title: string;
  body: string;
  /** The heading's id, where it names the step's table. */
  id?: string;
  children: ReactNode;
}

function Step({ number, title, body, id, children }: StepProps) {
  return (
    <li className="how__step">
      <span className="how__number">{number}</span>
      <h2 id={id} className="how__step-title">
        {title}
      </h2>
      <div className="how__step-body">
        <p className="how__step-text">{body}</p>
        <div className="page__panel how__panel">{children}</div>
      </div>
    </li>
  );
}

/** A few large figures side by side, each under its name. */
function Figures({ figures }: { figures: readonly { name: string; figure: string }[] }) {
  return (
    <dl className="how__figures">
      {figures.map(({ name, figure }) => (
        <div key={name}>
          <dt>{name}</dt>
          <dd>{figure}</dd>
        </div>
      ))}
    </dl>
  );
}

function MeterStep() {
  const { t } = useTranslation();
  const format = useFormats();
  const { from, to, generationWh, sites } = workedHalfHour;
  const [site1, site2, site3] = sites.map(({ consumptionWh }) => format.count(consumptionWh));
  const consumptionWh = sum(sites.map((site) => site.consumptionWh));
  const energy = (wh: number) => `${format.count(wh)} ${whUnit}`;

  return (
    <Step
      number={1}
      title={t('how.meters.title')}
      body={t('how.meters.body', {
        from,
        to,
        generation: format.count(generationWh),
        site1,
        site2,
        site3,
        consumption: format.count(consumptionWh),
      })}
    >
      <Figures
        figures={[
          { name: t('energy.solarMade'), figure: energy(generationWh) },
          { name: t('how.meters.used'), figure: energy(consumptionWh) },
          { name: t('how.meters.toTopUp'), figure: energy(consumptionWh - generationWh) },
        ]}
      />
    </Step>
  );
}

type ShareColumn = 'site' | 'used' | 'exact' | 'whole' | 'leftover' | 'gets';

/** Each site's share by demand: worked out exactly, cut to whole Wh, and the leftover handed out. */
function DemandStep() {
  const { t } = useTranslation();
  const format = useFormats();
  const { sites } = sharedByDemand;
  const leftover = (wh: number) => (wh === 0 ? nothing : `+${format.count(wh)}`);
  const leftoverWh = sum(sites.map((site) => site.leftoverWh));

  const rows = sites.map(
    ({ code, consumptionWh, exactWh, wholeWh, leftoverWh: given, solarWh }): PageRow<ShareColumn> => ({
      id: code,
      cells: {
        site: t('site.name', { number: numberAtEnd(code) }),
        used: format.count(consumptionWh),
        exact: format.exact(exactWh),
        whole: format.count(wholeWh),
        leftover: leftover(given),
        gets: <strong>{format.count(solarWh)}</strong>,
      },
    }),
  );

  return (
    <Step
      number={2}
      id="how-share"
      title={t('how.share.title')}
      body={t('how.share.body', {
        leftover: format.count(leftoverWh),
        generation: format.count(workedHalfHour.generationWh),
      })}
    >
      <PageTable
        labelledBy="how-share"
        className="how__table"
        columns={[
          { key: 'site', header: t('invoice.site'), className: 'page__whole' },
          { key: 'used', header: t('how.share.used'), className: 'page__figure' },
          { key: 'exact', header: t('how.share.exact'), className: 'page__figure' },
          { key: 'whole', header: t('how.share.whole'), className: 'page__figure' },
          { key: 'leftover', header: t('how.share.leftover'), className: 'page__figure' },
          { key: 'gets', header: t('how.share.gets'), className: 'page__figure' },
        ]}
        rows={rows}
        foot={
          <tr className="how__sum">
            <th scope="row">{t('column.total')}</th>
            <td className="page__figure">{format.count(sum(sites.map((site) => site.consumptionWh)))}</td>
            <td className="page__figure">{format.exact(sum(sites.map((site) => site.exactWh)))}</td>
            <td className="page__figure">{format.count(sum(sites.map((site) => site.wholeWh)))}</td>
            <td className="page__figure">{leftover(leftoverWh)}</td>
            <td className="page__figure">{format.count(sum(sites.map((site) => site.solarWh)))}</td>
          </tr>
        }
      />
    </Step>
  );
}

/** The same half-hour in both ways, side by side on one scale. */
function PercentStep() {
  const { t } = useTranslation();
  const format = useFormats();
  // The site that leaves some of its share unused, and the one that is short of the most.
  const giver = sharedByPercent.sites.find(({ unusedWh }) => unusedWh > 0)!;
  const short = [...sharedByPercent.sites].sort((a, b) => b.topUpWh - a.topUpWh)[0]!;

  return (
    <Step
      number={3}
      title={t('how.fixed.title')}
      body={t('how.fixed.body', {
        site: t('site.name', { number: numberAtEnd(giver.code) }),
        entitled: format.count(giver.exactWh),
        used: format.count(giver.consumptionWh),
        surplus: format.count(giver.unusedWh),
        otherSite: t('site.name', { number: numberAtEnd(short.code) }),
      })}
    >
      <div className="how__ways">
        <Way
          heading="sharing.byDemand"
          chart="how.fixed.demandChart"
          table="how.fixed.demandTable"
          shared={sharedByDemand}
        />
        <Way
          heading="how.fixed.heading"
          chart="how.fixed.fixedChart"
          table="how.fixed.fixedTable"
          shared={sharedByPercent}
        />
      </div>
      <EnergyLegend />
    </Step>
  );
}

interface WayProps {
  heading: Key;
  chart: Key;
  table: Key;
  shared: SharedHalfHour;
}

/** One way of sharing the half-hour: each site's solar and top-up as a bar, then the surplus, and the same in a table. */
function Way({ heading, chart, table, shared: { sites, surplusWh } }: WayProps) {
  const { t } = useTranslation();
  const format = useFormats();
  const siteName = (code: string) => t('site.name', { number: numberAtEnd(code) });

  return (
    <div>
      <h3 className="how__way-title">{t(heading)}</h3>
      <BarRows
        label={t(chart)}
        max={Math.max(...sites.map(({ consumptionWh }) => consumptionWh))}
        rows={[
          ...sites.map(({ code, solarWh, topUpWh }) => ({
            name: siteName(code),
            parts: [
              { value: solarWh, className: 'energy--solar' },
              { value: topUpWh, className: 'energy--top-up' },
            ],
            figure: `${format.count(solarWh)} + ${format.count(topUpWh)}`,
          })),
          {
            name: t('run.surplus'),
            parts: [{ value: surplusWh, className: 'energy--surplus' }],
            figure: format.count(surplusWh),
          },
        ]}
      />
      <ChartTable
        caption={t(table)}
        columns={[t('invoice.site'), t('energy.solarUsed'), t('energy.toppedUp'), t('run.surplus')]}
        rows={[
          ...sites.map(({ code, solarWh, topUpWh, unusedWh }) => ({
            name: siteName(code),
            figures: [solarWh, topUpWh, unusedWh].map(format.count),
          })),
          {
            name: t('column.total'),
            figures: [sum(sites.map((site) => site.solarWh)), sum(sites.map((site) => site.topUpWh)), surplusWh].map(
              format.count,
            ),
          },
        ]}
      />
    </div>
  );
}

/** The month's four energies, under its grid. */
function MonthFigures() {
  const { t } = useTranslation();
  const format = useFormats();
  const { generationWh, solarUsedWh, topUpWh, surplusWh } = totalsOf(halfHours);
  const energy = (wh: number) => `${format.kwh(wh)} ${kwhUnit}`;

  return (
    <Figures
      figures={[
        { name: t('energy.solarMade'), figure: energy(generationWh) },
        { name: t('how.month.solarUsed'), figure: energy(solarUsedWh) },
        { name: t('how.month.toppedUp'), figure: energy(topUpWh) },
        { name: t('run.surplus'), figure: energy(surplusWh) },
      ]}
    />
  );
}

type PriceColumn = 'site' | 'line' | 'product' | 'exact' | 'amount';

const lineNames: Record<DemoLineKind, Key> = { Ppa: 'line.solar', TopUp: 'line.topUp' };

/** The month's invoice: each line priced, their sum, the tax on it, and the total. */
function PriceStep() {
  const { t } = useTranslation();
  const format = useFormats();
  const { lines, taxRatePercent, taxYen, totalYen } = byDemand.invoice;
  const subtotalYen = sum(lines.map(({ amountYen }) => amountYen));

  const rows = lines.map(({ siteCode, kind, energyWh, unitPriceYenPerKwh, amountYen }, index): PageRow<PriceColumn> => {
    const sameSite = lines[index - 1]?.siteCode === siteCode;
    return {
      id: `${siteCode}-${kind}`,
      cells: {
        // A repeated site is hidden from the eye only: a screen reader reads each row on its own.
        site: (
          <span className={sameSite ? 'cds--visually-hidden' : undefined}>
            {t('site.name', { number: numberAtEnd(siteCode) })}
          </span>
        ),
        line: t(lineNames[kind]),
        // Where the two do not fit on one line, the sign stays with the energy.
        product: `${format.kwh(energyWh)}\u00a0× ${format.unitPrice(unitPriceYenPerKwh)}`,
        exact: format.exact((energyWh * unitPriceYenPerKwh) / 1000),
        amount: <strong>{format.yen(amountYen)}</strong>,
      },
    };
  });

  return (
    <Step
      number={5}
      id="how-price"
      title={t('how.price.title')}
      body={t('how.price.body', {
        taxByLine: format.yen(taxByLine(lines, taxRatePercent)),
        difference: format.yen(taxLostByLine),
      })}
    >
      <PageTable
        labelledBy="how-price"
        className="how__table how__invoice"
        columns={[
          { key: 'site', header: t('invoice.site'), className: 'page__whole' },
          { key: 'line', header: t('column.line'), className: 'page__whole' },
          { key: 'product', header: t('how.price.energyTimesPrice'), className: 'page__figure' },
          { key: 'exact', header: t('how.price.exact'), className: 'page__figure how__exact' },
          { key: 'amount', header: t('column.amount'), className: 'page__figure' },
        ]}
        rows={rows}
        foot={
          <>
            <tr className="how__sum">
              <th scope="row" colSpan={4}>
                {t('how.price.subtotal')}
              </th>
              <td className="page__figure">{format.yen(subtotalYen)}</td>
            </tr>
            <tr>
              <th scope="row" colSpan={3}>
                {t('how.price.tax', { rate: format.taxRate(taxRatePercent) })}
              </th>
              <td className="page__figure how__exact">{format.exact((subtotalYen * taxRatePercent) / 100)}</td>
              <td className="page__figure">
                <strong>{format.yen(taxYen)}</strong>
              </td>
            </tr>
            <tr className="how__sum how__total">
              <th scope="row" colSpan={4}>
                {t('column.total')}
              </th>
              <td className="page__figure">{format.yen(totalYen)}</td>
            </tr>
          </>
        }
      />
    </Step>
  );
}
