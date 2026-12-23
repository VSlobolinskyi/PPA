import { BreadcrumbItem, Button } from '@carbon/react';
import { ArrowRight, ChevronLeft, ChevronRight } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { useParams, useSearchParams } from 'react-router';
import { findCorrection } from '../api/correction';
import { isCustomerList } from '../api/customers';
import { isCustomerInvoiceList, type CustomerInvoiceItem } from '../api/invoices';
import { checkedRead } from '../api/shape';
import { useApiRead } from '../api/useApiRead';
import { useFormats } from '../format/useFormats';
import {
  correctionPath,
  customersPath,
  invoicePath,
  isBillingMonth,
  isGuid,
  isTenantKey,
  monthInvoicesPath,
  stepMonth,
} from '../routes/paths';
import { openingMonth } from '../shell/constants';
import { DemoBreadcrumb } from '../shell/DemoBreadcrumb';
import { Page } from '../shell/Page';
import { PageLink } from '../shell/PageLink';
import { PageTable, type PageRow } from '../shell/PageTable';
import { InvoiceStatusTags } from './InvoiceStatusTags';
import { NotFoundNotice, NotFoundScreen } from './NotFound';
import { ReadStates } from './ReadStates';

/** A customer's invoices of one billing month: the query string's `month`, or the opening month without one. */
export function MonthInvoicesScreen() {
  const { tenant = '', customerId = '' } = useParams();
  const [search] = useSearchParams();
  const month = search.get('month') ?? openingMonth;

  return isTenantKey(tenant) && isGuid(customerId) && isBillingMonth(month) ? (
    <MonthInvoices tenant={tenant} customerId={customerId} month={month} />
  ) : (
    <NotFoundScreen />
  );
}

interface MonthInvoicesProps {
  tenant: string;
  customerId: string;
  month: string;
}

function MonthInvoices({ tenant, customerId, month }: MonthInvoicesProps) {
  const { t } = useTranslation();
  const read = checkedRead(useApiRead<unknown>(monthInvoicesPath(tenant, customerId, month)), isCustomerInvoiceList);
  // The list of invoices does not name its customer, so the name comes from the tenant's customers. The path has no
  // month, so a step sends no second read, and without the name the screen keeps its own title.
  const customers = checkedRead(useApiRead<unknown>(customersPath(tenant)), isCustomerList).state;
  const customer =
    customers.kind === 'ok' ? customers.body.find(({ id }) => id.toLowerCase() === customerId.toLowerCase()) : undefined;
  const title = customer?.name ?? t('invoices.title');

  if (read.state.kind === 'notFound') {
    return (
      <Page>
        <NotFoundNotice />
      </Page>
    );
  }

  return (
    <Page wide>
      <DemoBreadcrumb tenant={tenant}>
        <BreadcrumbItem isCurrentPage>{title}</BreadcrumbItem>
      </DemoBreadcrumb>
      <h1 className="page__title">{title}</h1>
      <MonthStepper month={month} />
      <ReadStates read={read}>
        {(invoices) => <InvoicesTable tenant={tenant} customerId={customerId} month={month} invoices={invoices} />}
      </ReadStates>
    </Page>
  );
}

/** The month on screen between two buttons, each of which moves the URL's `month` by one. */
function MonthStepper({ month }: { month: string }) {
  const { t } = useTranslation();
  const format = useFormats();
  const [, setSearch] = useSearchParams();
  const previous = stepMonth(month, -1);
  const next = stepMonth(month, 1);

  return (
    <div className="month-stepper">
      <Button
        kind="ghost"
        size="md"
        hasIconOnly
        renderIcon={ChevronLeft}
        iconDescription={t('invoices.previousMonth')}
        disabled={!isBillingMonth(previous)}
        onClick={() => setSearch({ month: previous })}
      />
      <span className="month-stepper__month" aria-live="polite">
        {format.month(month)}
      </span>
      <Button
        kind="ghost"
        size="md"
        hasIconOnly
        renderIcon={ChevronRight}
        iconDescription={t('invoices.nextMonth')}
        disabled={!isBillingMonth(next)}
        onClick={() => setSearch({ month: next })}
      />
    </div>
  );
}

type InvoiceColumn = 'number' | 'status' | 'issueDate' | 'chain' | 'total';

interface InvoicesTableProps {
  tenant: string;
  customerId: string;
  month: string;
  invoices: CustomerInvoiceItem[];
}

/** The month's invoices, in the API's order. */
function InvoicesTable({ tenant, customerId, month, invoices }: InvoicesTableProps) {
  const { t } = useTranslation();
  const format = useFormats();

  const rows = invoices.map((invoice): PageRow<InvoiceColumn> => {
    const superseded = invoice.status === 'superseded';
    const total = format.yen(invoice.totalYen);
    return {
      id: invoice.id,
      className: superseded ? 'invoices__superseded' : undefined,
      cells: {
        number: (
          <PageLink to={invoicePath(tenant, invoice.id)} className="page__code">
            {invoice.number}
          </PageLink>
        ),
        status: <InvoiceStatusTags status={invoice.status} />,
        issueDate: invoice.issueDate && format.date(invoice.issueDate),
        chain: <Chain tenant={tenant} invoice={invoice} invoices={invoices} />,
        total: superseded ? <s className="invoices__old-total">{total}</s> : total,
      },
    };
  });

  return (
    <PageTable
      labelledBy="invoices-title"
      className="invoices__table"
      columns={[
        { key: 'number', header: t('invoices.number') },
        { key: 'status', header: t('invoices.status') },
        { key: 'issueDate', header: t('invoices.issueDate'), className: 'page__whole' },
        { key: 'chain', header: t('invoices.chain') },
        { key: 'total', header: t('invoices.total'), className: 'page__figure' },
      ]}
      rows={rows}
      empty={t('invoices.empty', { month: format.month(month) })}
    >
      <div className="invoices__head">
        <h2 id="invoices-title" className="invoices__title">
          {t('invoices.title')}
        </h2>
        <p className="invoices__note">{t('invoices.howCorrectionsWork')}</p>
        {findCorrection(invoices).kind === 'found' && (
          <PageLink to={correctionPath(tenant, customerId, month)} className="page__link invoices__correction">
            <span>{t('correction.fromMonth')}</span>
            <ArrowRight aria-hidden="true" />
          </PageLink>
        )}
      </div>
    </PageTable>
  );
}

interface ChainProps {
  tenant: string;
  invoice: CustomerInvoiceItem;
  invoices: CustomerInvoiceItem[];
}

/**
 * An invoice's place in its month's correction chain: the invoice it corrects, and the one that supersedes it. In the
 * middle of a chain it has both. A correction still a draft supersedes nothing yet, so it is not named.
 */
function Chain({ tenant, invoice, invoices }: ChainProps) {
  const { t } = useTranslation();
  const corrected = invoices.find(({ id }) => id === invoice.correctsInvoiceId);
  const correction =
    invoice.status === 'superseded' ? invoices.find((other) => other.correctsInvoiceId === invoice.id) : undefined;

  return (
    <div className="invoices__chain">
      {corrected && (
        <PageLink to={invoicePath(tenant, corrected.id)}>
          {t('invoices.corrects', { number: corrected.number })}
        </PageLink>
      )}
      {correction && (
        <PageLink to={invoicePath(tenant, correction.id)}>
          {t('invoices.supersededBy', { number: correction.number })}
        </PageLink>
      )}
    </div>
  );
}
