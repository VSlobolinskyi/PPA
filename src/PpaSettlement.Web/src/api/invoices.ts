import { isDate, isListOf, isMonth, isNullOr, isNumber, isObject, isOneOf, isText, isUtcInstant } from './shape';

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

/** What a line supplies: the site's share of the plant's output, or the retailer's supply of the rest. */
export type InvoiceLineKind = 'Ppa' | 'TopUp';

/** One line of an invoice, ordered by site and kind. */
export interface InvoiceLineItem {
  siteCode: string;
  kind: InvoiceLineKind;
  /** What was supplied (SPEC.md I2, item 3), in the API's own words. */
  description: string;
  energyWh: number;
  unitPriceYenPerKwh: number;
  /** A whole number of percent: 10 is 10%. */
  taxRatePercent: number;
  amountYen: number;
}

/** An invoice's tax at one rate (SPEC.md I2, items 4 and 5). */
export interface InvoiceTaxLineItem {
  taxRatePercent: number;
  taxableAmountYen: number;
  taxYen: number;
}

/** One invoice, as `GET /t/{key}/invoices/{id}` answers it. */
export interface InvoiceItem {
  /** The invoice's id, a GUID. */
  id: string;
  /** The id of the invoice's customer, a GUID. */
  customerId: string;
  number: string;
  status: InvoiceStatus;
  /** The date in Japan of its approval, `yyyy-MM-dd`; none for a draft. */
  issueDate: string | null;
  /** Who issued the invoice, and when; none for a draft. */
  approval: { approvedBy: string; approvedAtUtc: string } | null;
  /** The issued invoice this one corrects (SPEC.md I5), if it is a correction. */
  correctsInvoiceId: string | null;
  /** The issued invoice that corrects this one, which makes it superseded. */
  correctedByInvoiceId: string | null;
  /** Written `yyyy-MM`. */
  billingMonth: string;
  settlementRunId: string;
  createdAtUtc: string;
  totalYen: number;
  /** SPEC.md I2, item 1. */
  seller: { legalName: string; registrationNumber: string };
  /** The billing month's first and last day, `yyyy-MM-dd` (SPEC.md I2, item 2). */
  period: { from: string; to: string };
  /** SPEC.md I2, item 6. */
  buyer: { name: string };
  lines: InvoiceLineItem[];
  taxLines: InvoiceTaxLineItem[];
}

/** Whether a body is an invoice. */
export const isInvoice = isObject<InvoiceItem>({
  id: isText,
  customerId: isText,
  number: isText,
  status: isInvoiceStatus,
  issueDate: isNullOr(isDate),
  approval: isNullOr(isObject({ approvedBy: isText, approvedAtUtc: isUtcInstant })),
  correctsInvoiceId: isNullOr(isText),
  correctedByInvoiceId: isNullOr(isText),
  billingMonth: isMonth,
  settlementRunId: isText,
  createdAtUtc: isUtcInstant,
  totalYen: isNumber,
  seller: isObject({ legalName: isText, registrationNumber: isText }),
  period: isObject({ from: isDate, to: isDate }),
  buyer: isObject({ name: isText }),
  lines: isListOf(
    isObject<InvoiceLineItem>({
      siteCode: isText,
      kind: isOneOf('Ppa', 'TopUp'),
      description: isText,
      energyWh: isNumber,
      unitPriceYenPerKwh: isNumber,
      taxRatePercent: isNumber,
      amountYen: isNumber,
    }),
  ),
  taxLines: isListOf(
    isObject<InvoiceTaxLineItem>({ taxRatePercent: isNumber, taxableAmountYen: isNumber, taxYen: isNumber }),
  ),
});
