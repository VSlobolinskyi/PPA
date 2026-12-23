import { Breadcrumb, BreadcrumbItem, Tile } from '@carbon/react';
import { ArrowLeft } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { isCustomerList } from '../api/customers';
import { isRun, type RunItem, type RunSiteItem } from '../api/runs';
import { checkedRead } from '../api/shape';
import { useApiRead } from '../api/useApiRead';
import { useFormats } from '../format/useFormats';
import { customersPath, isGuid, isTenantKey, monthInvoicesPath, runPath } from '../routes/paths';
import { kwhUnit } from '../shell/constants';
import { Page } from '../shell/Page';
import { PageLink } from '../shell/PageLink';
import { PageTable, type PageRow } from '../shell/PageTable';
import { NotFoundNotice, NotFoundScreen } from './NotFound';
import { ReadStates } from './ReadStates';

/** One settlement run, for the tenant and the id in the path. */
export function RunScreen() {
  const { tenant = '', runId = '' } = useParams();
  return isTenantKey(tenant) && isGuid(runId) ? <TenantRun tenant={tenant} runId={runId} /> : <NotFoundScreen />;
}

function TenantRun({ tenant, runId }: { tenant: string; runId: string }) {
  const { t } = useTranslation();
  const format = useFormats();
  const read = checkedRead(useApiRead<unknown>(runPath(tenant, runId)), isRun);
  // The run does not name its customer, so the name comes from the tenant's customers. Without it, the breadcrumb's
  // step keeps the title of the screen it leads to.
  const customers = checkedRead(useApiRead<unknown>(customersPath(tenant)), isCustomerList).state;

  if (read.state.kind === 'notFound') {
    return (
      <Page>
        <NotFoundNotice />
      </Page>
    );
  }

  const run = read.state.kind === 'ok' ? read.state.body : undefined;
  const customer =
    run && customers.kind === 'ok'
      ? customers.body.find(({ id }) => id.toLowerCase() === run.customerId.toLowerCase())
      : undefined;
  return (
    <Page tenant={tenant} wide>
      <Breadcrumb aria-label={t('customers.breadcrumb')} noTrailingSlash className="run__breadcrumb">
        <BreadcrumbItem>
          <Link to="/">{t('customers.breadcrumbStart')}</Link>
        </BreadcrumbItem>
        <BreadcrumbItem>
          <Link to={customersPath(tenant)}>{tenant}</Link>
        </BreadcrumbItem>
        {run && (
          <BreadcrumbItem>
            <Link to={monthInvoicesPath(tenant, run.customerId, run.billingMonth)}>
              {`${customer?.name ?? t('invoices.title')} · ${format.month(run.billingMonth)}`}
            </Link>
          </BreadcrumbItem>
        )}
        <BreadcrumbItem isCurrentPage>{t('run.title')}</BreadcrumbItem>
      </Breadcrumb>
      <h1 className="page__title run__title">{t('run.title')}</h1>
      <ReadStates read={read}>{(body) => <RunFigures tenant={tenant} run={body} />}</ReadStates>
    </Page>
  );
}

/** The run's month: its totals, how the generation was split, and each site's part. */
function RunFigures({ tenant, run }: { tenant: string; run: RunItem }) {
  const { t } = useTranslation();
  const format = useFormats();
  // The run sends no allocated total. Whole Wh are added, before any formatting, so the sum is exact.
  const allocatedWh = run.sites.reduce((sum, site) => sum + site.ppaWh, 0);
  const month = format.month(run.billingMonth);

  return (
    <div className="run">
      <p className="run__calculated">
        {t('run.calculated', { month, time: t('invoice.jstTime', { time: format.jstTime(run.createdAtUtc) }) })}
      </p>

      <div className="run__totals">
        <EnergyTile label={t('run.generation')} wh={run.generationWh} />
        <EnergyTile label={t('run.allocated')} wh={allocatedWh} />
        <EnergyTile label={t('run.surplus')} wh={run.surplusWh} />
      </div>

      <Tile className="page__panel run__split">
        <Legend
          parts={[
            { kind: 'ppa', label: t('run.allocated') },
            { kind: 'surplus', label: t('run.surplus') },
          ]}
        />
        <Bar
          label={t('run.splitBar', {
            allocated: `${format.kwh(allocatedWh)} ${kwhUnit}`,
            surplus: `${format.kwh(run.surplusWh)} ${kwhUnit}`,
          })}
          scaleWh={run.generationWh}
          parts={[
            { kind: 'ppa', wh: allocatedWh },
            { kind: 'surplus', wh: run.surplusWh },
          ]}
        />
        <p className="run__rule">{t('run.rule')}</p>
      </Tile>

      <SitesTable sites={run.sites} />

      <PageLink to={monthInvoicesPath(tenant, run.customerId, run.billingMonth)} className="page__link run__back">
        <ArrowLeft aria-hidden="true" />
        <span>{t('run.back', { month })}</span>
      </PageLink>
    </div>
  );
}

function EnergyTile({ label, wh }: { label: string; wh: number }) {
  const format = useFormats();
  return (
    <Tile>
      <p className="run__total-label">{label}</p>
      <p className="run__total">
        {format.kwh(wh)} <span className="run__unit">{kwhUnit}</span>
      </p>
    </Tile>
  );
}

/** What a part of a bar stands for, which sets its colour. */
type PartKind = 'ppa' | 'topup' | 'surplus';

/** The colours of a bar's parts, each with its name. */
function Legend({ parts }: { parts: { kind: PartKind; label: string }[] }) {
  return (
    <ul className="run__legend">
      {parts.map(({ kind, label }) => (
        <li key={kind}>
          <span className={`run__swatch run__swatch--${kind}`} aria-hidden="true" />
          {label}
        </li>
      ))}
    </ul>
  );
}

interface BarProps {
  /** The bar in words, for a screen reader; without them the bar is hidden from it. */
  label?: string;
  /** The energy the bar's whole width stands for. */
  scaleWh: number;
  /** The parts, from the left, each starting where the one before it ends. */
  parts: { kind: PartKind; wh: number }[];
}

/** A bar drawn to scale: its parts' widths are percentages of `scaleWh`. */
function Bar({ label, scaleWh, parts }: BarProps) {
  // Where the whole is nothing, so is each part: a width of 0, not the NaN of 0 / 0.
  const percent = (wh: number) => (scaleWh > 0 ? (wh / scaleWh) * 100 : 0);
  const text = label === undefined ? { 'aria-hidden': true } : { role: 'img', 'aria-label': label };

  return (
    <svg className="run__bar" viewBox="0 0 100 10" preserveAspectRatio="none" {...text}>
      <rect className="run__part--track" width={100} height={10} />
      {parts.map(({ kind, wh }, index) => (
        <rect
          key={kind}
          className={`run__part--${kind}`}
          x={percent(parts.slice(0, index).reduce((sum, part) => sum + part.wh, 0))}
          width={percent(wh)}
          height={10}
        />
      ))}
    </svg>
  );
}

type SiteColumn = 'site' | 'consumption' | 'ppaShare' | 'topUp' | 'bar';

/** Each site's month totals, in the API's order, with a bar scaled to the largest site's consumption. */
function SitesTable({ sites }: { sites: RunSiteItem[] }) {
  const { t } = useTranslation();
  const format = useFormats();
  const largestWh = Math.max(0, ...sites.map((site) => site.consumptionWh));

  const rows = sites.map(
    (site): PageRow<SiteColumn> => ({
      id: site.code,
      cells: {
        site: <span className="page__code">{site.code}</span>,
        consumption: format.kwh(site.consumptionWh),
        ppaShare: format.kwh(site.ppaWh),
        topUp: format.kwh(site.topUpWh),
        bar: (
          <Bar
            scaleWh={largestWh}
            parts={[
              { kind: 'ppa', wh: site.ppaWh },
              { kind: 'topup', wh: site.topUpWh },
            ]}
          />
        ),
      },
    }),
  );

  return (
    <div className="page__panel">
      <PageTable
        labelledBy="run-sites"
        className="run__sites"
        columns={[
          { key: 'site', header: t('invoice.site'), className: 'page__whole' },
          { key: 'consumption', header: t('run.consumption'), className: 'page__figure' },
          { key: 'ppaShare', header: t('run.ppaShare'), className: 'page__figure' },
          { key: 'topUp', header: t('run.topUp'), className: 'page__figure' },
          { key: 'bar', header: t('run.siteBar'), headerHidden: true, className: 'run__bar-cell' },
        ]}
        rows={rows}
      >
        <div className="run__sites-head">
          <h2 id="run-sites" className="run__sites-title">
            {t('run.bySite')}
          </h2>
          <Legend
            parts={[
              { kind: 'ppa', label: t('invoice.kindPpa') },
              { kind: 'topup', label: t('invoice.kindTopUp') },
            ]}
          />
        </div>
      </PageTable>
    </div>
  );
}
