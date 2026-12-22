import { Link as CarbonLink, Tile } from '@carbon/react';
import { ArrowLeft } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Page } from '../shell/Page';

/** What a screen shows for a path, a tenant or a record that does not exist, with the way back to the start. */
export function NotFoundNotice() {
  const { t } = useTranslation();

  return (
    <Tile className="not-found">
      <h1 className="not-found__title">{t('notFound.title')}</h1>
      <p>{t('notFound.body')}</p>
      <CarbonLink as={Link} to="/" href="/" className="not-found__back">
        <ArrowLeft aria-hidden="true" />
        <span>{t('notFound.back')}</span>
      </CarbonLink>
    </Tile>
  );
}

/**
 * The screen for a path the page does not know. A screen that turns not found after a read returns the `Page` with the
 * notice itself, not this component: React then keeps the header it has, and a reader's focus in it.
 */
export function NotFoundScreen() {
  return (
    <Page>
      <NotFoundNotice />
    </Page>
  );
}
