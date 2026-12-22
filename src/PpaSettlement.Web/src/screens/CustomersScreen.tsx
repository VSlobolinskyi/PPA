import { Breadcrumb, BreadcrumbItem } from '@carbon/react';
import { ArrowRight } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { isCustomerList, type CustomerItem } from '../api/customers';
import { checkedRead } from '../api/shape';
import { useApiRead } from '../api/useApiRead';
import { customersPath, isTenantKey, monthInvoicesPath } from '../routes/paths';
import { openingMonth } from '../shell/constants';
import { Page } from '../shell/Page';
import { PageLink } from '../shell/PageLink';
import { PageTable } from '../shell/PageTable';
import { NotFoundNotice, NotFoundScreen } from './NotFound';
import { ReadStates } from './ReadStates';

/** The customers screen, for the tenant in the path. */
export function CustomersScreen() {
  const { tenant = '' } = useParams();
  return isTenantKey(tenant) ? <TenantCustomers tenant={tenant} /> : <NotFoundScreen />;
}

function TenantCustomers({ tenant }: { tenant: string }) {
  const { t } = useTranslation();
  const read = checkedRead(useApiRead<unknown>(customersPath(tenant)), isCustomerList);

  // A tenant the API does not know is not found: the page names it nowhere, the header's Tag included.
  if (read.state.kind === 'notFound') {
    return (
      <Page>
        <NotFoundNotice />
      </Page>
    );
  }

  return (
    <Page tenant={tenant}>
      <Breadcrumb aria-label={t('customers.breadcrumb')} noTrailingSlash>
        <BreadcrumbItem>
          <Link to="/">{t('customers.breadcrumbStart')}</Link>
        </BreadcrumbItem>
        <BreadcrumbItem isCurrentPage>{tenant}</BreadcrumbItem>
      </Breadcrumb>
      <h1 id="customers-title" className="page__title">
        {t('customers.title')}
      </h1>
      <ReadStates read={read}>{(customers) => <CustomersTable tenant={tenant} customers={customers} />}</ReadStates>
    </Page>
  );
}

// The ids of a row's two texts that name its link: the link's own text, the same in every row, then the customer's name.
const linkTextId = (customerId: string) => `invoices-link-${customerId}`;
const nameId = (customerId: string) => `customer-name-${customerId}`;

/** The customers in a table: each code and name exactly as the API sent them, and the way to each one's invoices. */
function CustomersTable({ tenant, customers }: { tenant: string; customers: CustomerItem[] }) {
  const { t } = useTranslation();

  return (
    <PageTable
      labelledBy="customers-title"
      columns={[
        { key: 'code', header: t('customers.code') },
        { key: 'name', header: t('customers.name') },
        { key: 'invoices', header: t('customers.invoices') },
      ]}
      rows={customers.map(({ id, code, name }) => ({
        id,
        cells: {
          code: <span className="page__code">{code}</span>,
          name: <span id={nameId(id)}>{name}</span>,
          invoices: (
            <PageLink
              to={monthInvoicesPath(tenant, id, openingMonth)}
              className="page__link"
              aria-labelledby={`${linkTextId(id)} ${nameId(id)}`}
            >
              <span id={linkTextId(id)}>{t('customers.invoicesLink')}</span>
              <ArrowRight aria-hidden="true" />
            </PageLink>
          ),
        },
      }))}
      empty={t('customers.empty')}
    />
  );
}
