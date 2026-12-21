import { isDate, isListOf, isNullOr, isNumber, isObject, isOneOf, isText, isUtcInstant } from './shape';

/**
 * An invoice's status: a draft has no approval, an issued one has, and a superseded one is corrected by another issued
 * invoice. So an issued invoice is the one that stands, even while a correction of it is still a draft.
 */
export type InvoiceStatus = 'draft' | 'issued' | 'superseded';

const isInvoiceStatus = isOneOf('draft', 'issued', 'superseded');

/** One invoice of a customer's month, as `GET /t/{key}/customers/{id}/invoices` answers it, oldest first. */
export interface CustomerInvoiceItem {
  /** The invoice's id, a GUID. */
  id: string;
  number: string;
  status: InvoiceStatus;
  /** The date in Japan of its approval, `yyyy-MM-dd`; none for a draft. */
  issueDate: string | null;
  /** The issued invoice this one corrects (SPEC.md I5), if it is a correction. */
  correctsInvoiceId: string | null;
  settlementRunId: string;
  createdAtUtc: string;
  totalYen: number;
}

/** Whether a body is a month's list of invoices. */
export const isCustomerInvoiceList = isListOf(
  isObject<CustomerInvoiceItem>({
    id: isText,
    number: isText,
    status: isInvoiceStatus,
    issueDate: isNullOr(isDate),
    correctsInvoiceId: isNullOr(isText),
    settlementRunId: isText,
    createdAtUtc: isUtcInstant,
    totalYen: isNumber,
  }),
);
