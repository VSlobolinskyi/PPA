import { BreadcrumbItem, Button, Tag } from '@carbon/react';
import { ArrowLeft, ArrowRight } from '@carbon/react/icons';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams, useSearchParams } from 'react-router';
import { combineReads } from '../api/combinedRead';
import { compareInvoices, findCorrection, type Comparison } from '../api/correction';
import { isCustomerInvoiceList, isInvoice, type InvoiceItem, type InvoiceLineKind } from '../api/invoices';
import { isRun, type RunItem } from '../api/runs';
import { checkedRead } from '../api/shape';
import { useApiRead, type ApiRead } from '../api/useApiRead';
import { useFormats } from '../format/useFormats';
import type { Key } from '../i18n/keys';
import { invoicePath, isBillingMonth, isGuid, isTenantKey, monthInvoicesPath, runPath } from '../routes/paths';
import { kwhUnit, openingMonth } from '../shell/constants';
import { DemoBreadcrumb } from '../shell/DemoBreadcrumb';
import { Page } from '../shell/Page';
import { PageLink } from '../shell/PageLink';
import { PageTable, type PageRow } from '../shell/PageTable';
import { NotFoundNotice, NotFoundScreen } from './NotFound';
import { ReadStates } from './ReadStates';

/** What a month's correction changed: the query string's `month`, or the opening month without one. */
export function CorrectionScreen() {
  const { tenant = '', customerId = '' } = useParams();
  const [search] = useSearchParams();
  const month = search.get('month') ?? openingMonth;

  return isTenantKey(tenant) && isGuid(customerId) && isBillingMonth(month) ? (
    <MonthCorrection tenant={tenant} customerId={customerId} month={month} />
  ) : (
    <NotFoundScreen />
  );
}

/** The two invoices and the run each of them prices. */
interface Pair {
  before: InvoiceItem;
  after: InvoiceItem;
  beforeRun: RunItem;
  afterRun: RunItem;
}

/** The month's correction, or none; or the state of the reads until they have all answered. */
function useCorrection(tenant: string, customerId: string, month: string): ApiRead<Pair | null> {
  const list = checkedRead(useApiRead<unknown>(monthInvoicesPath(tenant, customerId, month)), isCustomerInvoiceList);
  const found = list.state.kind === 'ok' ? findCorrection(list.state.body) : undefined;
  // The list names the other four, which are read at once.
  const pair = found?.kind === 'found' ? found : undefined;
  const pairRead = combineReads<Pair>({
    before: checkedRead(useApiRead<unknown>(pair ? invoicePath(tenant, pair.before.id) : null), isInvoice),
    after: checkedRead(useApiRead<unknown>(pair ? invoicePath(tenant, pair.after.id) : null), isInvoice),
    beforeRun: checkedRead(useApiRead<unknown>(pair ? runPath(tenant, pair.before.settlementRunId) : null), isRun),
    afterRun: checkedRead(useApiRead<unknown>(pair ? runPath(tenant, pair.after.settlementRunId) : null), isRun),
  });

  if (list.state.kind !== 'ok') {
    return { ...list, state: list.state };
  }
  switch (found?.kind) {
    case 'found':
      return pairRead;
    case 'none':
      return { ...list, state: { kind: 'ok', body: null } };
    default:
      return { ...list, state: { kind: 'error', status: 200 } };
  }
}

interface MonthCorrectionProps {
  tenant: string;
  customerId: string;
  month: string;
}

function MonthCorrection({ tenant, customerId, month }: MonthCorrectionProps) {
  const { t } = useTranslation();
  const format = useFormats();
  const read = useCorrection(tenant, customerId, month);

  if (read.state.kind === 'notFound') {
    return (
      <Page>
        <NotFoundNotice />
      </Page>
    );
  }

  const pair = read.state.kind === 'ok' ? read.state.body : undefined;
  const title = t(pair === null ? 'correction.none.title' : 'correction.title');
  const monthPath = monthInvoicesPath(tenant, customerId, month);
  return (
    <Page wide>
      <DemoBreadcrumb tenant={tenant} className="correction__breadcrumb">
        <BreadcrumbItem>
          {/* The buyer's name is on the invoices. Without it, the step keeps the title of the screen it leads to. */}
          <Link to={monthPath}>{`${pair?.after.buyer.name ?? t('invoices.title')} · ${format.month(month)}`}</Link>
        </BreadcrumbItem>
        <BreadcrumbItem isCurrentPage>{t('correction.title')}</BreadcrumbItem>
      </DemoBreadcrumb>
      <h1 id="correction-title" className="page__title">
        {title}
      </h1>
      <ReadStates read={read}>
        {(body) =>
          body ? (
            <Correction tenant={tenant} pair={body} />
          ) : (
            <>
              <p className="correction__lead">{t('correction.none.body', { month: format.month(month) })}</p>
              <PageLink to={monthPath} className="page__link">
                <ArrowLeft aria-hidden="true" />
                <span>{t('run.back', { month: format.month(month) })}</span>
              </PageLink>
            </>
          )
        }
      </ReadStates>
    </Page>
  );
}

/** A site's number, from a code such as S02, in the page's words; a code of another form is shown as it is. */
function useSiteName(): (code: string) => string {
  const { t } = useTranslation();
  return (code) => {
    const number = /^S0*([1-9]\d*)$/.exec(code)?.[1];
    return number === undefined ? code : t('site.name', { number });
  };
}

/** What happened, the two totals and their difference, the lines, and the ways on. */
function Correction({ tenant, pair }: { tenant: string; pair: Pair }) {
  const { t } = useTranslation();
  const format = useFormats();
  const siteName = useSiteName();
  const { before, after, beforeRun, afterRun } = pair;
  const comparison = compareInvoices(
    { invoice: before, surplusWh: beforeRun.surplusWh },
    { invoice: after, surplusWh: afterRun.surplusWh },
  );
  const { lines, solarFell, energyYen, taxYen, totalYen } = comparison;
  // A correction can move the surplus alone, which no invoice line holds.
  const otherwise = lines.some(({ changed }) => changed) ? 'correction.general' : 'correction.noLines';
  // Where energy and tax moved opposite ways, plain amounts would not add up to the difference above them.
  const partYen = (yen: number) => (energyYen * taxYen < 0 ? format.yenChange(yen) : format.yen(Math.abs(yen)));

  return (
    <>
      <p className="correction__lead">
        {solarFell
          ? t('correction.solarFell', {
              site: siteName(solarFell.siteCode),
              energy: `${format.kwh(solarFell.energyWh)} ${kwhUnit}`,
            })
          : t(otherwise)}
      </p>

      <div className="correction__totals">
        <InvoiceTotal
          tenant={tenant}
          invoice={before}
          total={<s className="correction__total correction__total--old">{format.yen(before.totalYen)}</s>}
          tag={<Tag type="gray">{t('invoiceStatus.superseded')}</Tag>}
        />
        <ArrowRight size={24} className="correction__arrow" aria-hidden="true" />
        <InvoiceTotal
          tenant={tenant}
          invoice={after}
          total={<span className="correction__total">{format.yen(after.totalYen)}</span>}
          tag={<Tag type="green">{t('invoiceStatus.current')}</Tag>}
        />
        <div className="correction__difference">
          <p className="correction__label">{t('correction.difference')}</p>
          <p className="correction__total">{format.yenChange(totalYen)}</p>
          <p className="correction__label">
            {t('correction.breakdown', { energy: partYen(energyYen), tax: partYen(taxYen) })}
          </p>
        </div>
      </div>

      <div className="page__panel correction__panel">
        <LinesTable pair={pair} comparison={comparison} />
      </div>

      <div className="correction__actions">
        <Button as={Link} to={invoicePath(tenant, after.id)}>
          {t('correction.openCurrent')}
        </Button>
        {before.correctsInvoiceId === null && (
          <Button as={Link} to={invoicePath(tenant, before.id)} kind="tertiary">
            {t('correction.openFirst')}
          </Button>
        )}
        <Button as={Link} to={runPath(tenant, after.settlementRunId)} kind="tertiary">
          {t('correction.seeSettlement')}
        </Button>
      </div>
    </>
  );
}

interface InvoiceTotalProps {
  tenant: string;
  invoice: InvoiceItem;
  total: ReactNode;
  tag: ReactNode;
}

function InvoiceTotal({ tenant, invoice, total, tag }: InvoiceTotalProps) {
  return (
    <div className="correction__invoice">
      <PageLink to={invoicePath(tenant, invoice.id)} className="page__code">
        {invoice.number}
      </PageLink>
      {total}
      {tag}
    </div>
  );
}

type LineColumn = 'site' | 'line' | 'beforeEnergy' | 'beforeAmount' | 'afterEnergy' | 'afterAmount' | 'change';

const lineNames: Record<InvoiceLineKind, Key> = { Ppa: 'line.solar', TopUp: 'line.topUp' };

/** Stands where there is nothing: a line that did not change, or an invoice without the line. */
const nothing = '–';

/** Both invoices' lines side by side, then the tax and the total. A changed row is marked at its edge and in bold. */
function LinesTable({ pair: { before, after }, comparison }: { pair: Pair; comparison: Comparison }) {
  const { t } = useTranslation();
  const format = useFormats();
  const siteName = useSiteName();
  const { lines, beforeTaxYen, afterTaxYen, taxYen, totalYen } = comparison;
  const changedClass = (changed: boolean) => (changed ? 'correction__changed' : undefined);

  const rows = lines.map((line, index): PageRow<LineColumn> => {
    const sameSite = lines[index - 1]?.siteCode === line.siteCode;
    return {
      id: `${line.siteCode}-${line.kind}`,
      className: changedClass(line.changed),
      cells: {
        // A repeated site is hidden from the eye only: a screen reader reads each row on its own.
        site: <span className={sameSite ? 'cds--visually-hidden' : undefined}>{siteName(line.siteCode)}</span>,
        line: t(lineNames[line.kind]),
        beforeEnergy: line.before ? format.kwh(line.before.energyWh) : nothing,
        beforeAmount: line.before ? format.yen(line.before.amountYen) : nothing,
        afterEnergy: line.after ? format.kwh(line.after.energyWh) : nothing,
        afterAmount: line.after ? format.yen(line.after.amountYen) : nothing,
        change: line.changed ? format.yenChange(line.changeYen) : nothing,
      },
    };
  });

  return (
    <PageTable
      labelledBy="correction-title"
      className="correction__lines"
      columns={[
        { key: 'site', header: t('invoice.site'), className: 'page__whole' },
        { key: 'line', header: t('column.line'), className: 'page__whole' },
        { key: 'beforeEnergy', header: t('correction.before'), className: 'page__figure' },
        { key: 'beforeAmount', header: t('column.amount'), className: 'page__figure' },
        { key: 'afterEnergy', header: t('correction.after'), className: 'page__figure' },
        { key: 'afterAmount', header: t('column.amount'), className: 'page__figure' },
        { key: 'change', header: t('correction.change'), className: 'page__figure correction__change' },
      ]}
      rows={rows}
      foot={
        <>
          <tr className={changedClass(taxYen !== 0)}>
            <th scope="row" colSpan={3}>
              {t('correction.tax')}
            </th>
            <td className="page__figure">{format.yen(beforeTaxYen)}</td>
            <td />
            <td className="page__figure">{format.yen(afterTaxYen)}</td>
            <td className="page__figure correction__change">{taxYen === 0 ? nothing : format.yenChange(taxYen)}</td>
          </tr>
          <tr className="correction__sum">
            <th scope="row" colSpan={3}>
              {t('column.total')}
            </th>
            <td className="page__figure">{format.yen(before.totalYen)}</td>
            <td />
            <td className="page__figure">{format.yen(after.totalYen)}</td>
            <td className="page__figure">{format.yenChange(totalYen)}</td>
          </tr>
        </>
      }
    />
  );
}
