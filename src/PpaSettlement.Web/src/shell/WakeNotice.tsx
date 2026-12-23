import { IconButton, Theme } from '@carbon/react';
import { ArrowRight, Close } from '@carbon/react/icons';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { matchPath, useLocation } from 'react-router';
import { demoPath, sitePages } from '../routes/paths';
import { PageLink } from './PageLink';
import { useDarkScheme } from './useDarkScheme';
import { storedVisit, storeVisit, wakeDatabase, type Visit } from './wake';

type Notice = 'waking' | 'ready';

/**
 * Wakes the sleeping database for a visit that opens one of the site's own pages, so the demo is ready when the reader
 * gets to it, and says so in the window's corner while it takes. An awake database shows nothing. It stands beside the
 * routes, not in a screen, so the read and the notice outlive a move from page to page.
 *
 * A visit that opens on one of the demo's screens sends nothing: that screen's own read wakes the database. Once a demo
 * screen has opened, no notice shows again in the visit: the screen says itself whether the database is awake, and the
 * notice, which hears of it only at its next retry, could say otherwise. The read goes on unseen.
 */
export function WakeNotice() {
  const { t } = useTranslation();
  const dark = useDarkScheme();
  const { pathname } = useLocation();
  const onDemo = matchPath('/t/*', pathname) !== null;
  const onSitePage = sitePages.some(({ path }) => matchPath(path, pathname) !== null);

  const [visit, setVisit] = useState<Visit>(
    () => storedVisit() ?? { read: onDemo ? 'ended' : 'unsent', quiet: onDemo },
  );
  const [wanted, setWanted] = useState(false);
  const [notice, setNotice] = useState<Notice | null>(null);
  const shown = visit.quiet ? null : notice;

  // Settled while rendering, so that no notice is on a demo screen for a moment and gone.
  if (onSitePage && visit.read !== 'ended' && !wanted) {
    setWanted(true);
  }
  if (onDemo && !visit.quiet) {
    setVisit({ ...visit, quiet: true });
  }

  useEffect(() => storeVisit(visit), [visit]);

  useEffect(() => {
    if (!wanted) {
      return;
    }
    return wakeDatabase((step) => {
      setNotice(step === 'waking' || step === 'ready' ? step : null);
      setVisit((current) => ({ ...current, read: step === 'ready' || step === 'ended' ? 'ended' : 'started' }));
    });
  }, [wanted]);

  // The words' element is there before them, as a screen reader needs to announce them. The link and the button are
  // outside it, so they are not read out with them.
  return (
    <Theme theme={dark ? 'g100' : 'white'} className={shown ? `wake wake--${shown}` : 'wake'}>
      <div className="wake__text">
        <div role="status">
          {shown && <p className="wake__title">{t(`wake.${shown}.title`)}</p>}
          {shown === 'waking' && <p className="wake__body">{t('wake.waking.body')}</p>}
        </div>
        {shown === 'ready' && (
          <PageLink to={demoPath} className="page__link wake__link">
            {t('shell.openDemo')} <ArrowRight aria-hidden="true" />
          </PageLink>
        )}
      </div>
      {shown && (
        <IconButton
          kind="ghost"
          size="sm"
          align="left"
          label={t('wake.close')}
          className="wake__close"
          onClick={() => setVisit((current) => ({ ...current, quiet: true }))}
        >
          <Close />
        </IconButton>
      )}
    </Theme>
  );
}
