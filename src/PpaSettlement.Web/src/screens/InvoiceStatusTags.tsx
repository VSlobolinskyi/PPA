import { Tag } from '@carbon/react';
import { useTranslation } from 'react-i18next';
import type { InvoiceStatus } from '../api/invoices';

const tagTypes = { draft: 'outline', issued: 'blue', superseded: 'gray', current: 'green' } as const;

/** One word on an invoice's status as a Carbon Tag, in the one look it has on every screen. */
export function InvoiceStatusTag({ status }: { status: InvoiceStatus | 'current' }) {
  const { t } = useTranslation();
  return <Tag type={tagTypes[status]}>{t(`invoiceStatus.${status}`)}</Tag>;
}

/** An invoice's status as Carbon Tags. An issued invoice is the one that stands, so it carries Current beside it. */
export function InvoiceStatusTags({ status }: { status: InvoiceStatus }) {
  if (status !== 'issued') {
    return <InvoiceStatusTag status={status} />;
  }
  return (
    <span className="invoice-status">
      <InvoiceStatusTag status="issued" />
      <InvoiceStatusTag status="current" />
    </span>
  );
}
