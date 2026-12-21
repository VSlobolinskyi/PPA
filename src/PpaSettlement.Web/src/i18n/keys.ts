/**
 * Every text key the page uses, in one list. Each locale file holds exactly these keys (the parity tests), and the
 * type `Key` makes a mistyped key fail at compile time. The product's name and the two language labels are not keys:
 * they read the same in both languages (`src/shell/constants.ts`).
 */
export const keys = [
  // The frame: the header and the footer, on every screen.
  'shell.skipToContent',
  'shell.languageSwitch',
  'shell.tenantTag',
  'shell.synthetic',

  // The start screen.
  'start.title',
  'start.introService',
  'start.introTenants',
  'start.chooseTenant',
  'start.tenantA',
  'start.tenantB',

  // A tenant's customers.
  'customers.breadcrumb',
  'customers.breadcrumbStart',
  'customers.title',
  'customers.code',
  'customers.name',
  'customers.invoices',
  'customers.invoicesLink',
  'customers.empty',

  // A customer's invoices of a month.
  'invoices.title',
  'invoices.howCorrectionsWork',
  'invoices.previousMonth',
  'invoices.nextMonth',
  'invoices.number',
  'invoices.status',
  'invoices.issueDate',
  'invoices.chain',
  'invoices.total',
  'invoices.corrects',
  'invoices.supersededBy',
  'invoices.empty',

  // An invoice's status, on its Tags.
  'invoiceStatus.draft',
  'invoiceStatus.issued',
  'invoiceStatus.superseded',
  'invoiceStatus.current',

  // An invoice: the notices on its correction chain, then the document from top to bottom.
  'invoice.correction.title',
  'invoice.correction.body',
  'invoice.correction.link',
  'invoice.superseded.title',
  'invoice.superseded.body',
  'invoice.superseded.link',
  'invoice.qualified',
  'invoice.title',
  'invoice.period',
  'invoice.billedTo',
  'invoice.buyerName',
  'invoice.from',
  'invoice.registrationNumber',
  'invoice.amountDue',
  'invoice.lines',
  'invoice.site',
  'invoice.item',
  'invoice.kindPpa',
  'invoice.kindTopUp',
  'invoice.energy',
  'invoice.unitPrice',
  'invoice.taxRate',
  'invoice.amount',
  'invoice.rounding',
  'invoice.byTaxRate',
  'invoice.taxableAt',
  'invoice.taxAt',
  'invoice.total',
  'invoice.approval',
  'invoice.approvedBy',
  'invoice.approvedAt',
  'invoice.jstTime',
  'invoice.run',

  // A settlement run, from top to bottom.
  'run.title',
  'run.calculated',
  'run.generation',
  'run.allocated',
  'run.surplus',
  'run.splitBar',
  'run.rule',
  'run.bySite',
  'run.consumption',
  'run.ppaShare',
  'run.topUp',
  'run.siteBar',
  'run.back',

  // Carbon's DataTable, its translateWithId ids.
  'table.expandAll',
  'table.collapseAll',
  'table.expandRow',
  'table.collapseRow',
  'table.selectAll',
  'table.unselectAll',
  'table.selectRow',
  'table.unselectRow',

  // Not found: an unknown path, or a tenant or record the API does not know.
  'notFound.title',
  'notFound.body',
  'notFound.back',

  // The states of a read: loading, the database waking up, the rate limit, an error.
  'state.loading',
  'state.loadingIcon',
  'state.waking.title',
  'state.waking.body',
  'state.waking.retrying',
  'state.waking.paused',
  'state.limited.title',
  'state.limited.body',
  'state.limited.waiting',
  'state.error.title',
  'state.error.body',
  'state.error.retry',

  // Carbon's InlineNotification, its statusIconDescription for each kind.
  'state.icon.info',
  'state.icon.warning',
  'state.icon.error',
] as const;

/** One text key of the page. */
export type Key = (typeof keys)[number];

/**
 * The values each text takes, written `{{name}}` in it, for the keys that take any. Both languages' texts must hold
 * exactly these (the parity tests), so no text loses a number or a month.
 */
export const placeholders: Partial<Record<Key, readonly string[]>> = {
  'invoices.corrects': ['number'],
  'invoices.supersededBy': ['number'],
  'invoices.empty': ['month'],
  'invoice.buyerName': ['name'],
  'invoice.taxableAt': ['rate'],
  'invoice.taxAt': ['rate'],
  'invoice.jstTime': ['time'],
  'run.calculated': ['month', 'time'],
  'run.splitBar': ['allocated', 'surplus'],
  'run.back': ['month'],
};
