import { Content, Theme } from '@carbon/react';
import type { ReactNode } from 'react';
import { SiteFooter } from './SiteFooter';
import { SiteHeader } from './SiteHeader';
import { useDarkScheme } from './useDarkScheme';

export interface PageProps {
  /** Whether the screen takes the wide column, for a table of many columns or a document. */
  wide?: boolean;
  children: ReactNode;
}

/**
 * One screen's frame: the site's header, the screen's content, and the site's footer. The theme is the reader's choice,
 * else the system's setting: Carbon's White in light, and its g100 in dark.
 */
export function Page({ wide = false, children }: PageProps) {
  const dark = useDarkScheme();

  return (
    <Theme theme={dark ? 'g100' : 'white'} className="page">
      <SiteHeader />
      <Content id="main-content" className="page__content">
        <div className="page__column">
          <div className={wide ? 'page__body page__body--wide' : 'page__body'}>{children}</div>
        </div>
      </Content>
      <SiteFooter />
    </Theme>
  );
}
