import type { CustomerInvoiceItem, InvoiceItem, InvoiceLineItem, InvoiceLineKind } from './invoices';

/** What a month's list says about its correction (SPEC.md I5). */
export type FoundCorrection =
  /** The month's current invoice, and the one it corrects. */
  | { kind: 'found'; before: CustomerInvoiceItem; after: CustomerInvoiceItem }
  /** No issued invoice of the month corrects another; a correction still a draft replaces nothing yet. */
  | { kind: 'none' }
  /** The current invoice corrects one that the month's list does not hold, which the API's commands never write. */
  | { kind: 'broken' };

/** The month's current invoice beside the one it corrects: in a longer chain, its last two issued invoices. */
export function findCorrection(invoices: CustomerInvoiceItem[]): FoundCorrection {
  const after = invoices.find(({ status, correctsInvoiceId }) => status === 'issued' && correctsInvoiceId !== null);
  if (!after) {
    return { kind: 'none' };
  }
  const before = invoices.find(({ id }) => id === after.correctsInvoiceId);
  return before ? { kind: 'found', before, after } : { kind: 'broken' };
}

/** One site's line of one kind on both invoices; where one invoice has no such line, its side is missing. */
export interface ComparedLine {
  siteCode: string;
  kind: InvoiceLineKind;
  before?: InvoiceLineItem;
  after?: InvoiceLineItem;
  /** By how many yen the line moved; a missing side counts as nothing. */
  changeYen: number;
  /** Whether its energy or its amount moved, or one side is missing. */
  changed: boolean;
}

export interface Comparison {
  /** Every line of either invoice, in the API's order: by site, the solar share before the top-up. */
  lines: ComparedLine[];
  /** Each invoice's tax, over all its rates. */
  beforeTaxYen: number;
  afterTaxYen: number;
  /** The differences: the later invoice less the earlier. */
  energyYen: number;
  taxYen: number;
  totalYen: number;
  surplusWh: number;
  /**
   * Set only when the whole change is that one site's solar share fell, the surplus rose by as much, and the invoice
   * corrected is the month's first.
   */
  solarFell?: { siteCode: string; energyWh: number };
}

/** An invoice with the surplus of the run it prices, which the invoice itself does not hold. */
export interface SettledInvoice {
  invoice: InvoiceItem;
  surplusWh: number;
}

const kinds: readonly InvoiceLineKind[] = ['Ppa', 'TopUp'];

function keyed(lines: InvoiceLineItem[]): Map<string, InvoiceLineItem> {
  return new Map(lines.map((line) => [`${line.siteCode}/${line.kind}`, line]));
}

function inOrder(a: ComparedLine, b: ComparedLine): number {
  if (a.siteCode !== b.siteCode) {
    return a.siteCode < b.siteCode ? -1 : 1;
  }
  return kinds.indexOf(a.kind) - kinds.indexOf(b.kind);
}

function compareLines(beforeLines: InvoiceLineItem[], afterLines: InvoiceLineItem[]): ComparedLine[] {
  const befores = keyed(beforeLines);
  const afters = keyed(afterLines);
  return [...new Map([...befores, ...afters])]
    .map(([key, { siteCode, kind }]): ComparedLine => {
      const before = befores.get(key);
      const after = afters.get(key);
      return {
        siteCode,
        kind,
        before,
        after,
        changeYen: (after?.amountYen ?? 0) - (before?.amountYen ?? 0),
        changed: before?.energyWh !== after?.energyWh || before?.amountYen !== after?.amountYen,
      };
    })
    .sort(inOrder);
}

function taxOf(invoice: InvoiceItem): number {
  return invoice.taxLines.reduce((sum, { taxYen }) => sum + taxYen, 0);
}

/** What changed from an invoice to the one that corrects it. Whole Wh and whole yen, so every difference is exact. */
export function compareInvoices(before: SettledInvoice, after: SettledInvoice): Comparison {
  const lines = compareLines(before.invoice.lines, after.invoice.lines);
  const beforeTaxYen = taxOf(before.invoice);
  const afterTaxYen = taxOf(after.invoice);
  const surplusWh = after.surplusWh - before.surplusWh;

  const [only, ...others] = lines.filter(({ changed }) => changed);
  const fellWh = only?.before && only.after ? only.before.energyWh - only.after.energyWh : 0;
  const solarFell =
    only?.kind === 'Ppa' &&
    others.length === 0 &&
    fellWh > 0 &&
    surplusWh === fellWh &&
    before.invoice.correctsInvoiceId === null;

  return {
    lines,
    beforeTaxYen,
    afterTaxYen,
    energyYen: lines.reduce((sum, { changeYen }) => sum + changeYen, 0),
    taxYen: afterTaxYen - beforeTaxYen,
    totalYen: after.invoice.totalYen - before.invoice.totalYen,
    surplusWh,
    solarFell: solarFell ? { siteCode: only.siteCode, energyWh: fellWh } : undefined,
  };
}
