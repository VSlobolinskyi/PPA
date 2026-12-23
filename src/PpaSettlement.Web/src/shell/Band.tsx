import type { ReactNode } from 'react';

export interface BandProps {
  /** Whether the band has the tint that sets it off from the page's own ground. */
  tint?: boolean;
  className?: string;
  children: ReactNode;
}

/** A part of a page as wide as the window, its content in the one column. For a `Page` with `bands`. */
export function Band({ tint = false, className, children }: BandProps) {
  return (
    <section className={['band', tint && 'band--tint', className].filter(Boolean).join(' ')}>
      <div className="page__column">{children}</div>
    </section>
  );
}
