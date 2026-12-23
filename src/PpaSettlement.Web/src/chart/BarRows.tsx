export interface BarRow {
  name: string;
  /** The bar's parts in order, each with the class that sets its colour, if it has one of its own; one of 0 is not drawn. */
  parts: readonly { value: number; className?: string }[];
  /** The bar's figure, at its right. */
  figure: string;
}

export interface BarRowsProps {
  /** The chart's name, for a screen reader. */
  label: string;
  /** The value a bar of the whole width stands for. */
  max: number;
  rows: readonly BarRow[];
}

/**
 * Bars on one scale, a line each, with a name before and a figure after. A screen reader meets one named image: the
 * figures are for it in the `ChartTable` that follows every use.
 */
export function BarRows({ label, max, rows }: BarRowsProps) {
  return (
    <div className="bar-rows" role="img" aria-label={label}>
      {rows.map(({ name, parts, figure }) => (
        <div key={name} className="bar-rows__row">
          <span className="bar-rows__name">{name}</span>
          <span className="bar-rows__bar">
            {parts.map(
              ({ value, className }, index) =>
                value > 0 && (
                  <span
                    key={index}
                    className={['bar-rows__part', className].filter(Boolean).join(' ')}
                    style={{ inlineSize: `${(value / max) * 100}%` }}
                  />
                ),
            )}
          </span>
          <span className="bar-rows__figure">{figure}</span>
        </div>
      ))}
    </div>
  );
}
