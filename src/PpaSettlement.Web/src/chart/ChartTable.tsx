import { useId } from 'react';
import { useTranslation } from 'react-i18next';

export interface ChartTableProps {
  caption: string;
  /** The header of the rows' names, then of each figure. */
  columns: readonly string[];
  rows: readonly { name: string; figures: readonly string[] }[];
}

/** The most rows a table shows without a box of its own to scroll in. */
const rowsInFull = 8;

/** A chart's figures as a table, under the chart and closed until asked for. A long one scrolls in its own box. */
export function ChartTable({ caption, columns, rows }: ChartTableProps) {
  const { t } = useTranslation();
  const id = useId();
  const scrolls = rows.length > rowsInFull ? { role: 'region', 'aria-labelledby': id, tabIndex: 0 } : undefined;

  return (
    <details className="chart-table">
      <summary>{t('chart.asTable')}</summary>
      <div className="chart-table__scroll" {...scrolls}>
        <table>
          <caption id={id}>{caption}</caption>
          <thead className="site__phrases">
            <tr>
              {columns.map((column) => (
                <th key={column} scope="col">
                  {column}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map(({ name, figures }) => (
              <tr key={name}>
                <th scope="row">{name}</th>
                {figures.map((figure, index) => (
                  <td key={columns[index + 1]}>{figure}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </details>
  );
}
