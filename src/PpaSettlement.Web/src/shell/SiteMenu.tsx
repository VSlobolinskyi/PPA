import { Button, HeaderMenuButton, HeaderPanel, SideNavLink } from '@carbon/react';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router';
import { demoPath, sitePages } from '../routes/paths';
import { ThemeMenuItem } from './ThemeSwitch';

/** The width from which the header shows the pages itself: Carbon's `lg`, where its styles hide the menu's button. */
const unfolded = '(min-width: 66rem)';

/**
 * The menu of a narrow header: a button, and while it is open a panel with the site's pages, the theme switch and the
 * way into the demo. Escape and a followed link close it and give the focus back to the button; a press or a focus
 * anywhere else, or a window widened past the fold, only closes it.
 *
 * Carbon's own Escape on the panel gives the focus back by setting `location.href`, which would add a step to the
 * browser's history, so the panel's listeners are off and the menu has these.
 */
export function SiteMenu() {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  const [open, setOpen] = useState(false);
  const menu = useRef<HTMLDivElement>(null);

  // Carbon's button takes no ref; it is the menu's first.
  const closeToButton = () => {
    setOpen(false);
    menu.current?.querySelector('button')?.focus();
  };

  useEffect(() => {
    if (!open) {
      return;
    }
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        closeToButton();
      }
    };
    const onElsewhere = (event: Event) => {
      if (event.target instanceof Node && !menu.current?.contains(event.target)) {
        setOpen(false);
      }
    };
    const onWiden = (event: MediaQueryListEvent) => {
      if (event.matches) {
        setOpen(false);
      }
    };
    const wide = typeof window.matchMedia === 'function' ? window.matchMedia(unfolded) : undefined;

    document.addEventListener('keydown', onKeyDown);
    document.addEventListener('pointerdown', onElsewhere);
    document.addEventListener('focusin', onElsewhere);
    wide?.addEventListener('change', onWiden);
    return () => {
      document.removeEventListener('keydown', onKeyDown);
      document.removeEventListener('pointerdown', onElsewhere);
      document.removeEventListener('focusin', onElsewhere);
      wide?.removeEventListener('change', onWiden);
    };
  }, [open]);

  return (
    <div ref={menu} className="site-menu">
      <HeaderMenuButton
        aria-label={t(open ? 'shell.menu.close' : 'shell.menu.open')}
        aria-expanded={open}
        isActive={open}
        onClick={() => setOpen(!open)}
      />
      {open && (
        <HeaderPanel expanded addFocusListeners={false} className="site-menu__panel">
          <nav aria-label={t('shell.nav.label')}>
            <ul>
              {sitePages.map(({ path, name }) => (
                <SideNavLink
                  key={path}
                  as={Link}
                  to={path}
                  large
                  tabIndex={0}
                  isActive={pathname === path}
                  onClick={closeToButton}
                >
                  {t(name)}
                </SideNavLink>
              ))}
            </ul>
          </nav>
          <ThemeMenuItem />
          <Button as={Link} to={demoPath} size="lg" className="site-menu__demo" onClick={closeToButton}>
            {t('shell.openDemo')}
          </Button>
        </HeaderPanel>
      )}
    </div>
  );
}
