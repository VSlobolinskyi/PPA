import { Button, Header, HeaderGlobalBar, HeaderMenuItem, HeaderName, HeaderNavigation, SkipToContent } from '@carbon/react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { demoPath, sitePages } from '../routes/paths';
import { productName } from './constants';
import { LanguageSwitch } from './LanguageSwitch';
import { SiteMenu } from './SiteMenu';
import { ThemeSwitch } from './ThemeSwitch';

/**
 * The header of every screen: the product's name, the site's pages with the one being read marked, the two switches and
 * the way into the demo. Below Carbon's `lg` width the pages, the theme switch and the demo fold into the menu.
 */
export function SiteHeader() {
  const { t } = useTranslation();
  const { pathname } = useLocation();

  return (
    <Header aria-label={productName} className="site-header">
      <SkipToContent href="#main-content">{t('shell.skipToContent')}</SkipToContent>
      <HeaderName as={Link} to="/" prefix="">
        {productName}
      </HeaderName>
      <HeaderNavigation aria-label={t('shell.nav.label')}>
        {sitePages.map(({ path, name }) => (
          <HeaderMenuItem key={path} as={Link} to={path} aria-current={pathname === path ? 'page' : undefined}>
            {t(name)}
          </HeaderMenuItem>
        ))}
      </HeaderNavigation>
      <HeaderGlobalBar>
        <LanguageSwitch />
        <div className="site-header__wide">
          <ThemeSwitch />
          <Button as={Link} to={demoPath} size="md" className="site-header__demo">
            {t('shell.openDemo')}
          </Button>
        </div>
        <SiteMenu />
      </HeaderGlobalBar>
    </Header>
  );
}
