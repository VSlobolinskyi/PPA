import { Link } from '@carbon/react';
import { ArrowUpRight } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { authorName, footerLinks } from './constants';

/** The footer of every screen: who made the site, where to read more, and that its data is invented. */
export function SiteFooter() {
  const { t } = useTranslation();

  return (
    <footer className="site-footer">
      <div className="page__column">
        <div className="site-footer__line">
          <span>{t('shell.footer.madeBy', { name: authorName })}</span>
          <ul className="site-footer__links">
            {footerLinks.map(({ href, name }) => (
              <li key={href}>
                <Link href={href} target="_blank" rel="noopener noreferrer">
                  {t(name)} <span className="cds--visually-hidden">{t('shell.newTab')}</span>
                  <ArrowUpRight aria-hidden="true" />
                </Link>
              </li>
            ))}
          </ul>
        </div>
        <p>{t('shell.footer.note')}</p>
      </div>
    </footer>
  );
}
