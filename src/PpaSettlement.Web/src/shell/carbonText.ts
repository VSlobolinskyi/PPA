import type { TFunction } from 'i18next';
import type { Key } from '../i18n/keys';

/** Carbon DataTable's built-in strings, by the id its `translateWithId` is asked for, and the page's key for each. */
export const tableTextKeys = {
  'carbon.table.all.expand': 'table.expandAll',
  'carbon.table.all.collapse': 'table.collapseAll',
  'carbon.table.row.expand': 'table.expandRow',
  'carbon.table.row.collapse': 'table.collapseRow',
  'carbon.table.all.select': 'table.selectAll',
  'carbon.table.all.unselect': 'table.unselectAll',
  'carbon.table.row.select': 'table.selectRow',
  'carbon.table.row.unselect': 'table.unselectRow',
} as const satisfies Record<string, Key>;

/** A DataTable's `translateWithId`: Carbon's string for `id`, from the payload of the language on screen. */
export function translateTableId(t: TFunction, id: string): string {
  const key = (tableTextKeys as Record<string, Key | undefined>)[id];
  return key === undefined ? id : t(key);
}
