import {
  Breadcrumb,
  BreadcrumbItem,
  DataTable,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableHeader,
  TableRow,
} from '@carbon/react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import type { CustomerItem } from '../api/customers';
import { useApiRead } from '../api/useApiRead';
import { translateTableId } from '../shell/carbonText';
import { Page } from '../shell/Page';
import { NotFoundNotice, NotFoundScreen } from './NotFound';
import { ReadStates } from './ReadStates';

/** A tenant's key as a path segment can hold it: letters, digits, `-` and `_`. Anything else is no tenant. */
const tenantKeyPattern = /^[A-Za-z0-9_-]+$/;

/** The customers screen, for the tenant in the path. */
export function CustomersScreen() {
  const { tenant = '' } = useParams();
  return tenantKeyPattern.test(tenant) ? <TenantCustomers tenant={tenant} /> : <NotFoundScreen />;
}

function TenantCustomers({ tenant }: { tenant: string }) {
  const { t } = useTranslation();
  const read = useApiRead<CustomerItem[]>(`/t/${tenant}/customers`);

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
      <ReadStates read={read}>{(customers) => <CustomersTable customers={customers} />}</ReadStates>
    </Page>
  );
}

/** The customers in a DataTable: each code and name exactly as the API sent them. */
function CustomersTable({ customers }: { customers: CustomerItem[] }) {
  const { t } = useTranslation();
  const headers = [
    { key: 'code', header: t('customers.code') },
    { key: 'name', header: t('customers.name') },
  ];
  const rows = customers.map(({ id, code, name }) => ({ id, code, name }));

  return (
    <DataTable rows={rows} headers={headers} translateWithId={(id: string) => translateTableId(t, id)}>
      {({ rows: tableRows, headers: tableHeaders, getTableProps, getHeaderProps, getRowProps }) => (
        <TableContainer>
          <Table {...getTableProps()} aria-labelledby="customers-title">
            <TableHead>
              <TableRow>
                {tableHeaders.map((header) => {
                  const { key, ...headerProps } = getHeaderProps({ header });
                  return (
                    <TableHeader key={key} {...headerProps}>
                      {header.header}
                    </TableHeader>
                  );
                })}
              </TableRow>
            </TableHead>
            <TableBody>
              {tableRows.length === 0 ? (
                <TableRow>
                  <TableCell colSpan={tableHeaders.length}>{t('customers.empty')}</TableCell>
                </TableRow>
              ) : (
                tableRows.map((row) => {
                  const { key, ...rowProps } = getRowProps({ row });
                  return (
                    <TableRow key={key} {...rowProps}>
                      {row.cells.map((cell) => (
                        <TableCell key={cell.id} className={cell.info.header === 'code' ? 'page__code' : undefined}>
                          {cell.value}
                        </TableCell>
                      ))}
                    </TableRow>
                  );
                })
              )}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </DataTable>
  );
}
