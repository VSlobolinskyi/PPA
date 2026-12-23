import { Content, Header, HeaderGlobalBar, HeaderName, SkipToContent, Tag, Theme } from '@carbon/react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { productName } from './constants';
import { LanguageSwitch } from './LanguageSwitch';
import { ThemeSwitch } from './ThemeSwitch';
import { useDarkScheme } from './useDarkScheme';

export interface PageProps {
  /** The tenant whose screen this is, shown as a Tag in the header; none on the start screen and on not found. */
  tenant?: string;
  /** Whether the line on synthetic data closes the screen; the start screen carries that line in its own text. */
  footer?: boolean;
  /** Whether the screen takes the wide column, for a table of many columns or a document. */
  wide?: boolean;
  children: ReactNode;
}

/**
 * One screen's frame: the UI Shell header with the product's name, the tenant, the language switch and the theme
 * switch; the screen's content; and the footer. The theme is the reader's choice, else the system's setting: in light,
 * the content is Carbon's g10 under a White header, and in dark both are g100.
 */
export function Page({ tenant, footer = true, wide = false, children }: PageProps) {
  const { t } = useTranslation();
  const dark = useDarkScheme();
  const body = wide ? 'page__body page__body--wide' : 'page__body';

  return (
    <Theme theme={dark ? 'g100' : 'g10'} className="page">
      <Theme theme={dark ? 'g100' : 'white'}>
        <Header aria-label={productName}>
          <SkipToContent href="#main-content">{t('shell.skipToContent')}</SkipToContent>
          <HeaderName as={Link} to="/" prefix="">
            {productName}
          </HeaderName>
          {tenant !== undefined && (
            <Tag className="page__tenant" type="gray" size="sm">
              <span className="page__tenant-word">{t('shell.tenantTag')}</span>{' '}
              <span className="page__code">{tenant}</span>
            </Tag>
          )}
          <HeaderGlobalBar>
            <LanguageSwitch />
            <ThemeSwitch />
          </HeaderGlobalBar>
        </Header>
      </Theme>
      <Content id="main-content" className="page__content">
        <div className={body}>{children}</div>
      </Content>
      {footer && (
        <footer className="page__footer">
          <p className={body}>{t('shell.synthetic')}</p>
        </footer>
      )}
    </Theme>
  );
}
