import {
  DataTable,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableHeader,
  TableRow,
} from '@carbon/react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { translateTableId } from './carbonText';
import { ScrollBox } from './ScrollBox';

export interface PageColumn<K extends string> {
  key: K;
  header: string;
  /** Whether the header is for a screen reader only, over a column that needs none for the eye. */
  headerHidden?: boolean;
  /** Applied to the column's header and cells. */
  className?: string;
}

export interface PageRow<K extends string> {
  id: string;
  className?: string;
  /** What each column shows for this row. */
  cells: Record<K, ReactNode>;
}

export interface PageTableProps<K extends string> {
  /** The id of the heading that names the table. */
  labelledBy: string;
  columns: PageColumn<K>[];
  rows: PageRow<K>[];
  /** The one line shown in the table's body when it has no rows. */
  empty?: string;
  /** Rows under the body that sum it up, as `tr` elements: their cells may span columns. */
  foot?: ReactNode;
  className?: string;
  /** What stands above the table, in its container. */
  children?: ReactNode;
}

/** A header's words, where a Japanese bracket's part stays whole: a header too long for one line breaks before it. */
function HeaderText({ text }: { text: string }) {
  return text.split(/(?=（)/).map((part) => (
    <span key={part} className={part.startsWith('（') ? 'page__whole' : undefined}>
      {part}
    </span>
  ));
}

/** A table of the page: Carbon's DataTable, in a box that scrolls on its own when the screen is narrower. */
export function PageTable<K extends string>({
  labelledBy,
  columns,
  rows,
  empty,
  foot,
  className,
  children,
}: PageTableProps<K>) {
  const { t } = useTranslation();
  const columnClass = new Map<string, string | undefined>(columns.map((column) => [column.key, column.className]));
  const hiddenHeaders = new Set<string>(columns.filter((column) => column.headerHidden).map(({ key }) => key));
  const rowById = new Map(rows.map((row) => [row.id, row]));

  return (
    <DataTable
      rows={rows.map(({ id }) => ({ id }))}
      headers={columns.map(({ key, header }) => ({ key, header }))}
      translateWithId={(id: string) => translateTableId(t, id)}
    >
      {({ rows: tableRows, headers, getTableProps, getHeaderProps, getRowProps }) => (
        <TableContainer>
          {children}
          <ScrollBox labelledBy={labelledBy}>
            <Table {...getTableProps()} aria-labelledby={labelledBy} className={className}>
              <TableHead>
                <TableRow>
                  {headers.map((header) => {
                    const { key, ...headerProps } = getHeaderProps({ header });
                    return (
                      <TableHeader key={key} {...headerProps} className={columnClass.get(header.key)}>
                        {hiddenHeaders.has(header.key) ? (
                          <span className="page__hidden-header">
                            <span className="cds--visually-hidden">{header.header}</span>
                          </span>
                        ) : (
                          <HeaderText text={String(header.header)} />
                        )}
                      </TableHeader>
                    );
                  })}
                </TableRow>
              </TableHead>
              <TableBody>
                {tableRows.length === 0 && empty !== undefined && (
                  <TableRow>
                    <TableCell colSpan={headers.length}>{empty}</TableCell>
                  </TableRow>
                )}
                {tableRows.map((tableRow) => {
                  const { key, ...rowProps } = getRowProps({ row: tableRow });
                  const row = rowById.get(tableRow.id);
                  return (
                    <TableRow key={key} {...rowProps} className={row?.className}>
                      {columns.map((column) => (
                        <TableCell key={column.key} className={column.className}>
                          {row?.cells[column.key]}
                        </TableCell>
                      ))}
                    </TableRow>
                  );
                })}
              </TableBody>
              {foot !== undefined && <tfoot>{foot}</tfoot>}
            </Table>
          </ScrollBox>
        </TableContainer>
      )}
    </DataTable>
  );
}
