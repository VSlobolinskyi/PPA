import { Link as CarbonLink } from '@carbon/react';
import type { ReactNode } from 'react';
import { Link } from 'react-router';

export interface PageLinkProps {
  to: string;
  className?: string;
  /** The ids of the elements that name the link, for a screen reader, where its own text is not enough. */
  'aria-labelledby'?: string;
  /** The id of the element that describes the link, for a screen reader. */
  'aria-describedby'?: string;
  children: ReactNode;
}

/** Carbon's link to another of the page's screens, followed with no reload. */
export function PageLink({ to, children, ...rest }: PageLinkProps) {
  return (
    <CarbonLink as={Link} to={to} href={to} {...rest}>
      {children}
    </CarbonLink>
  );
}
