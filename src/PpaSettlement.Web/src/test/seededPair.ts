import type { CustomerInvoiceItem, InvoiceItem, InvoiceLineItem, InvoiceLineKind } from '../api/invoices';
import type { RunItem } from '../api/runs';

// The seed's November 2026 for tenant A, as the API answers it: the first invoice, its correction, and the run behind
// each. One reading of site S02 was corrected in between.

export const customerId = '6f1d1c52-0d36-4c1e-9a43-1b2a3c4d5e60';

export function line(siteCode: string, kind: InvoiceLineKind, energyWh: number, amountYen: number): InvoiceLineItem {
  const supplied = kind === 'Ppa' ? 'PPA share' : 'top-up';
  return {
    siteCode,
    kind,
    description: `Electricity, ${supplied}, site ${siteCode}, 2026-11`,
    energyWh,
    unitPriceYenPerKwh: kind === 'Ppa' ? 18.4 : 24.85,
    taxRatePercent: 10,
    amountYen,
  };
}

export const firstInvoice: InvoiceItem = {
  id: 'cf125448-cf6b-4a5e-9c1f-f2fe2372f9fe',
  customerId,
  number: 'tenant-a-202611-C01-1',
  status: 'superseded',
  issueDate: '2026-12-19',
  approval: { approvedBy: 'Seed Approver (synthetic)', approvedAtUtc: '2026-12-19T14:02:00Z' },
  correctsInvoiceId: null,
  correctedByInvoiceId: 'd990109f-5892-4989-9fe7-6b18b1856921',
  billingMonth: '2026-11',
  settlementRunId: '11111111-2222-4333-8444-555555555551',
  createdAtUtc: '2026-12-19T14:00:00Z',
  totalYen: 50911,
  seller: { legalName: 'Example Retail A (synthetic)', registrationNumber: 'T0000000000001' },
  period: { from: '2026-11-01', to: '2026-11-30' },
  buyer: { name: 'Sample Buyer A (synthetic)' },
  lines: [
    line('S01', 'Ppa', 295730, 5441),
    line('S01', 'TopUp', 359470, 8932),
    line('S02', 'Ppa', 490073, 9017),
    line('S02', 'TopUp', 597127, 14838),
    line('S03', 'Ppa', 165785, 3050),
    line('S03', 'TopUp', 201415, 5005),
  ],
  taxLines: [{ taxRatePercent: 10, taxableAmountYen: 46283, taxYen: 4628 }],
};

export const secondInvoice: InvoiceItem = {
  ...firstInvoice,
  id: 'd990109f-5892-4989-9fe7-6b18b1856921',
  number: 'tenant-a-202611-C01-2',
  status: 'issued',
  correctsInvoiceId: firstInvoice.id,
  correctedByInvoiceId: null,
  settlementRunId: '11111111-2222-4333-8444-555555555552',
  createdAtUtc: '2026-12-19T14:04:00Z',
  totalYen: 50905,
  lines: firstInvoice.lines.map((of) => (of.energyWh === 490073 ? line('S02', 'Ppa', 489823, 9012) : of)),
  taxLines: [{ taxRatePercent: 10, taxableAmountYen: 46278, taxYen: 4627 }],
};

export const firstRun: RunItem = {
  id: firstInvoice.settlementRunId,
  customerId,
  billingMonth: '2026-11',
  createdAtUtc: '2026-12-19T13:59:00Z',
  generationWh: 1560000,
  surplusWh: 608412,
  sites: [],
};

export const secondRun: RunItem = { ...firstRun, id: secondInvoice.settlementRunId, surplusWh: 608662 };

/** The invoice as its month's list answers it. */
export function listed(invoice: InvoiceItem): CustomerInvoiceItem {
  const { id, number, status, issueDate, correctsInvoiceId, settlementRunId, createdAtUtc, totalYen } = invoice;
  return { id, number, status, issueDate, correctsInvoiceId, settlementRunId, createdAtUtc, totalYen };
}
