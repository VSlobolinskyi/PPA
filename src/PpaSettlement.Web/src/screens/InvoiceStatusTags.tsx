import { Tag } from '@carbon/react';
import { useTranslation } from 'react-i18next';
import type { InvoiceStatus } from '../api/invoices';

/** An invoice's status as Carbon Tags. An issued invoice is the one that stands, so it carries Current beside it. */
export function InvoiceStatusTags({ status }: { status: InvoiceStatus }) {
  const { t } = useTranslation();

  switch (status) {
    case 'draft':
      return <Tag type="outline">{t('invoiceStatus.draft')}</Tag>;
    case 'superseded':
      return <Tag type="gray">{t('invoiceStatus.superseded')}</Tag>;
    case 'issued':
      return (
        <span className="invoice-status">
          <Tag type="blue">{t('invoiceStatus.issued')}</Tag>
          <Tag type="green">{t('invoiceStatus.current')}</Tag>
        </span>
      );
  }
}
