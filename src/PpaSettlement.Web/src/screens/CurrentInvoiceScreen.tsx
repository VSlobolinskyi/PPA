import { BreadcrumbItem } from '@carbon/react';
import { ArrowLeft } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { Navigate, useParams, useSearchParams } from 'react-router';
import { isCustomerInvoiceList } from '../api/invoices';
import { checkedRead } from '../api/shape';
import { useApiRead } from '../api/useApiRead';
import { useFormats } from '../format/useFormats';
import { invoicePath, isBillingMonth, isGuid, isTenantKey, monthInvoicesPath } from '../routes/paths';
import { openingMonth } from '../shell/constants';
import { DemoBreadcrumb } from '../shell/DemoBreadcrumb';
import { Page } from '../shell/Page';
import { PageLink } from '../shell/PageLink';
import { NotFoundNotice, NotFoundScreen } from './NotFound';
import { ReadStates } from './ReadStates';

/**
 * The way to a month's current invoice for a link that cannot know its id, which differs in every database: the query
 * string's `month`, or the opening month without one.
 */
export function CurrentInvoiceScreen() {
  const { tenant = '', customerId = '' } = useParams();
  const [search] = useSearchParams();
  const month = search.get('month') ?? openingMonth;

  return isTenantKey(tenant) && isGuid(customerId) && isBillingMonth(month) ? (
    <CurrentInvoice tenant={tenant} customerId={customerId} month={month} />
  ) : (
    <NotFoundScreen />
  );
}

interface CurrentInvoiceProps {
  tenant: string;
  customerId: string;
  month: string;
}

/**
 * Reads the month's invoices once and moves on to the issued one, which is the current one. The invoice takes this
 * screen's place in the browser's history, so Back returns to the page the link was on.
 */
function CurrentInvoice({ tenant, customerId, month }: CurrentInvoiceProps) {
  const { t } = useTranslation();
  const format = useFormats();
  const monthPath = monthInvoicesPath(tenant, customerId, month);
  const read = checkedRead(useApiRead<unknown>(monthPath), isCustomerInvoiceList);

  if (read.state.kind === 'notFound') {
    return (
      <Page>
        <NotFoundNotice />
      </Page>
    );
  }

  const current = read.state.kind === 'ok' ? read.state.body.find(({ status }) => status === 'issued') : undefined;
  if (current) {
    return <Navigate to={invoicePath(tenant, current.id)} replace />;
  }

  const title = t(read.state.kind === 'ok' ? 'currentInvoice.none.title' : 'invoice.title');
  return (
    <Page>
      <DemoBreadcrumb tenant={tenant}>
        <BreadcrumbItem isCurrentPage>{title}</BreadcrumbItem>
      </DemoBreadcrumb>
      <h1 className="page__title">{title}</h1>
      <ReadStates read={read}>
        {() => (
          <>
            <p className="current-invoice__none">{t('currentInvoice.none.body', { month: format.month(month) })}</p>
            <PageLink to={monthPath} className="page__link">
              <ArrowLeft aria-hidden="true" />
              <span>{t('run.back', { month: format.month(month) })}</span>
            </PageLink>
          </>
        )}
      </ReadStates>
    </Page>
  );
}
