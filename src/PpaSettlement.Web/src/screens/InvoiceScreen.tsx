import { BreadcrumbItem, Callout, Tile } from '@carbon/react';
import { ArrowLeft, ArrowRight } from '@carbon/react/icons';
import { useId } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { isInvoice, type InvoiceItem, type InvoiceLineItem, type InvoiceLineKind } from '../api/invoices';
import { checkedRead } from '../api/shape';
import { useApiRead } from '../api/useApiRead';
import { useFormats } from '../format/useFormats';
import type { Key } from '../i18n/keys';
import { correctionPath, invoicePath, isGuid, isTenantKey, monthInvoicesPath, runPath } from '../routes/paths';
import { DemoBreadcrumb } from '../shell/DemoBreadcrumb';
import { Page } from '../shell/Page';
import { PageLink } from '../shell/PageLink';
import { PageTable, type PageRow } from '../shell/PageTable';
import { InvoiceStatusTags } from './InvoiceStatusTags';
import { NotFoundNotice, NotFoundScreen } from './NotFound';
import { ReadStates } from './ReadStates';

/** One invoice, for the tenant and the id in the path. */
export function InvoiceScreen() {
  const { tenant = '', invoiceId = '' } = useParams();
  return isTenantKey(tenant) && isGuid(invoiceId) ? (
    <TenantInvoice tenant={tenant} invoiceId={invoiceId} />
  ) : (
    <NotFoundScreen />
  );
}

function TenantInvoice({ tenant, invoiceId }: { tenant: string; invoiceId: string }) {
  const format = useFormats();
  const read = checkedRead(useApiRead<unknown>(invoicePath(tenant, invoiceId)), isInvoice);

  if (read.state.kind === 'notFound') {
    return (
      <Page>
        <NotFoundNotice />
      </Page>
    );
  }

  const invoice = read.state.kind === 'ok' ? read.state.body : undefined;
  return (
    <Page wide>
      <DemoBreadcrumb tenant={tenant} className="invoice__breadcrumb">
        {invoice && (
          <BreadcrumbItem>
            <Link to={monthInvoicesPath(tenant, invoice.customerId, invoice.billingMonth)}>
              {`${invoice.buyer.name} · ${format.month(invoice.billingMonth)}`}
            </Link>
          </BreadcrumbItem>
        )}
        {invoice && <BreadcrumbItem isCurrentPage>{invoice.number}</BreadcrumbItem>}
      </DemoBreadcrumb>
      <ReadStates read={read}>
        {(body) => (
          <>
            <ChainNotices tenant={tenant} invoice={body} />
            <InvoiceDocument tenant={tenant} invoice={body} />
          </>
        )}
      </ReadStates>
    </Page>
  );
}

/**
 * Where the invoice stands in its correction chain (SPEC.md I5): what it corrects, and what supersedes it. An invoice
 * in the middle of a chain shows both. The current correction, and a superseded invoice, lead to the month's comparison
 * too; a draft does not, since it has replaced nothing yet.
 */
function ChainNotices({ tenant, invoice }: { tenant: string; invoice: InvoiceItem }) {
  const { t } = useTranslation();
  const correctionTitle = useId();
  const supersededTitle = useId();
  const compare = (describedBy: string) => (
    <PageLink
      to={correctionPath(tenant, invoice.customerId, invoice.billingMonth)}
      className="page__link"
      aria-describedby={describedBy}
    >
      <span>{t('correction.fromInvoice')}</span>
      <ArrowRight aria-hidden="true" />
    </PageLink>
  );

  // Carbon's Callout, not its InlineNotification, which throws when it holds a link.
  return (
    <>
      {invoice.correctsInvoiceId !== null && (
        <Callout
          className="invoice__notice"
          kind="info"
          lowContrast
          titleId={correctionTitle}
          title={t('invoice.correction.title')}
          subtitle={t('invoice.correction.body')}
          statusIconDescription={t('state.icon.info')}
        >
          <div className="invoice__links">
            <PageLink
              to={invoicePath(tenant, invoice.correctsInvoiceId)}
              className="page__link"
              aria-describedby={correctionTitle}
            >
              <ArrowLeft aria-hidden="true" />
              <span>{t('invoice.correction.link')}</span>
            </PageLink>
            {invoice.status === 'issued' && compare(correctionTitle)}
          </div>
        </Callout>
      )}
      {invoice.correctedByInvoiceId !== null && (
        <Callout
          className="invoice__notice"
          kind="warning"
          lowContrast
          titleId={supersededTitle}
          title={t('invoice.superseded.title')}
          subtitle={t('invoice.superseded.body')}
          statusIconDescription={t('state.icon.warning')}
        >
          <div className="invoice__links">
            <PageLink
              to={invoicePath(tenant, invoice.correctedByInvoiceId)}
              className="page__link"
              aria-describedby={supersededTitle}
            >
              <span>{t('invoice.superseded.link')}</span>
              <ArrowRight aria-hidden="true" />
            </PageLink>
            {compare(supersededTitle)}
          </div>
        </Callout>
      )}
    </>
  );
}

/**
 * The invoice as a document, with the six items of a qualified invoice (SPEC.md I2). Every name, number and
 * description is the API's own text, and every amount its own figure: the page adds nothing up.
 */
function InvoiceDocument({ tenant, invoice }: { tenant: string; invoice: InvoiceItem }) {
  const { t } = useTranslation();
  const format = useFormats();

  return (
    <Tile className="page__panel invoice">
      <header className="invoice__head">
        <div>
          <p className="invoice__label">{t('invoice.qualified')}</p>
          <h1 className="invoice__title">{t('invoice.title')}</h1>
          <InvoiceStatusTags status={invoice.status} />
        </div>
        <dl className="invoice__facts">
          <dt>{t('invoices.number')}</dt>
          <dd className="page__code">{invoice.number}</dd>
          {invoice.issueDate !== null && (
            <>
              <dt>{t('invoices.issueDate')}</dt>
              <dd>{format.date(invoice.issueDate)}</dd>
            </>
          )}
          <dt>{t('invoice.period')}</dt>
          <dd>{format.period(invoice.period.from, invoice.period.to)}</dd>
        </dl>
      </header>

      <div className="invoice__parties">
        <section>
          <h2 className="invoice__party">{t('invoice.billedTo')}</h2>
          <p className="invoice__buyer">{t('invoice.buyerName', { name: invoice.buyer.name })}</p>
        </section>
        <section>
          <h2 className="invoice__party">{t('invoice.from')}</h2>
          <p className="invoice__seller">{invoice.seller.legalName}</p>
          <p>
            <span className="invoice__label">{t('invoice.registrationNumber')}</span>{' '}
            <span className="page__code">{invoice.seller.registrationNumber}</span>
          </p>
        </section>
      </div>

      <Tile className="invoice__due">
        <p className="invoice__due-label">{t('invoice.amountDue')}</p>
        <p className="invoice__due-amount">{format.yen(invoice.totalYen)}</p>
      </Tile>

      <h2 id="invoice-lines" className="cds--visually-hidden">
        {t('invoice.lines')}
      </h2>
      <LinesTable lines={invoice.lines} />

      <div className="invoice__tax">
        <p className="invoice__rounding">{t('invoice.rounding')}</p>
        <TaxTable invoice={invoice} />
      </div>

      <footer className="invoice__foot">
        {invoice.approval !== null && (
          <section>
            <h2 className="invoice__party">{t('invoice.approval')}</h2>
            <dl className="invoice__facts invoice__facts--approval">
              <dt>{t('invoice.approvedBy')}</dt>
              <dd>{invoice.approval.approvedBy}</dd>
              <dt>{t('invoice.approvedAt')}</dt>
              <dd>{t('invoice.jstTime', { time: format.jstTime(invoice.approval.approvedAtUtc) })}</dd>
            </dl>
          </section>
        )}
        <PageLink to={runPath(tenant, invoice.settlementRunId)} className="page__link">
          <span>{t('invoice.run')}</span>
          <ArrowRight aria-hidden="true" />
        </PageLink>
      </footer>
    </Tile>
  );
}

type LineColumn = 'site' | 'item' | 'energy' | 'unitPrice' | 'taxRate' | 'amount';

const kindNames: Record<InvoiceLineKind, Key> = { Ppa: 'invoice.kindPpa', TopUp: 'invoice.kindTopUp' };

/** The invoice's lines, in the API's order: by site, each site's code shown once. */
function LinesTable({ lines }: { lines: InvoiceLineItem[] }) {
  const { t } = useTranslation();
  const format = useFormats();

  const rows = lines.map((line, index): PageRow<LineColumn> => {
    const sameSite = lines[index - 1]?.siteCode === line.siteCode;
    const next = lines[index + 1];
    return {
      id: String(index),
      className: next && next.siteCode !== line.siteCode ? 'invoice__site-end' : undefined,
      cells: {
        // A repeated code is hidden from the eye only: a screen reader reads each row on its own.
        site: <span className={sameSite ? 'cds--visually-hidden' : 'page__code'}>{line.siteCode}</span>,
        item: (
          <>
            <span className="invoice__kind">{t(kindNames[line.kind])}</span>
            <span className="invoice__description">{line.description}</span>
          </>
        ),
        energy: format.kwh(line.energyWh),
        unitPrice: format.unitPrice(line.unitPriceYenPerKwh),
        taxRate: format.taxRate(line.taxRatePercent),
        amount: format.yen(line.amountYen),
      },
    };
  });

  return (
    <PageTable
      labelledBy="invoice-lines"
      className="invoice__lines"
      columns={[
        { key: 'site', header: t('invoice.site'), className: 'invoice__site' },
        { key: 'item', header: t('invoice.item') },
        { key: 'energy', header: t('invoice.energy'), className: 'page__figure' },
        { key: 'unitPrice', header: t('invoice.unitPrice'), className: 'page__figure' },
        { key: 'taxRate', header: t('invoice.taxRate'), className: 'page__figure' },
        { key: 'amount', header: t('invoice.amount'), className: 'page__figure' },
      ]}
      rows={rows}
    />
  );
}

/** For each tax rate, the taxable amount and the tax on it; then the total. */
function TaxTable({ invoice }: { invoice: InvoiceItem }) {
  const { t } = useTranslation();
  const format = useFormats();

  return (
    <table className="invoice__tax-table">
      <caption>{t('invoice.byTaxRate')}</caption>
      {invoice.taxLines.map(({ taxRatePercent, taxableAmountYen, taxYen }) => (
        <tbody key={taxRatePercent}>
          <tr>
            <th scope="row">{t('invoice.taxableAt', { rate: format.taxRate(taxRatePercent) })}</th>
            <td>{format.yen(taxableAmountYen)}</td>
          </tr>
          <tr>
            <th scope="row">{t('invoice.taxAt', { rate: format.taxRate(taxRatePercent) })}</th>
            <td>{format.yen(taxYen)}</td>
          </tr>
        </tbody>
      ))}
      <tfoot>
        <tr>
          <th scope="row">{t('invoice.total')}</th>
          <td>{format.yen(invoice.totalYen)}</td>
        </tr>
      </tfoot>
    </table>
  );
}
