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
  'customers.empty',

  // Carbon's DataTable, its translateWithId ids.
  'table.expandAll',
  'table.collapseAll',
  'table.expandRow',
  'table.collapseRow',
  'table.selectAll',
  'table.unselectAll',
  'table.selectRow',
  'table.unselectRow',

  // Not found: an unknown path.
  'notFound.title',
  'notFound.body',
  'notFound.back',
] as const;

/** One text key of the page. */
export type Key = (typeof keys)[number];
