import { Button, DataTableSkeleton, InlineLoading, InlineNotification } from '@carbon/react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { ApiRead } from '../api/useApiRead';
import { NotFoundNotice } from './NotFound';

/**
 * How long the database may stay asleep before the waking notice adds that it may be paused for the rest of the month,
 * in seconds waited: six of the API's 30-second waits. The page keeps retrying past it, with no ceiling: rule R4 says
 * the page retries by itself, a wake-up can run long, and the requests, one every 30 seconds for each of the screen's
 * reads, stop as soon as the reader leaves the screen.
 */
export const monthlyPauseAfterSeconds = 180;

export interface ReadStatesProps<T> {
  read: ApiRead<T>;
  /** What the screen shows once the read has answered. */
  children: (body: T) => ReactNode;
}

/**
 * What a screen shows for one read of the API: a skeleton while it loads; a short wait, never an error, while the
 * database wakes up or the rate limit holds; not found; an error with a retry; and the screen's own content once the
 * answer is in.
 */
export function ReadStates<T>({ read, children }: ReadStatesProps<T>) {
  const { t } = useTranslation();
  const { state, waitedSeconds, retry } = read;

  switch (state.kind) {
    case 'loading':
      return (
        <div role="status" className="read-state">
          <span className="cds--visually-hidden">{t('state.loading')}</span>
          <DataTableSkeleton columnCount={2} rowCount={3} showHeader={false} showToolbar={false} />
        </div>
      );
    case 'waking':
      return (
        <InlineNotification
          className="read-state"
          kind="info"
          lowContrast
          hideCloseButton
          title={t('state.waking.title')}
          subtitle={t('state.waking.body')}
          statusIconDescription={t('state.icon.info')}
        >
          <InlineLoading description={t('state.waking.retrying')} iconDescription={t('state.loadingIcon')} />
          {waitedSeconds >= monthlyPauseAfterSeconds && <p className="read-state__note">{t('state.waking.paused')}</p>}
        </InlineNotification>
      );
    case 'limited':
      return (
        <InlineNotification
          className="read-state"
          kind="warning"
          lowContrast
          hideCloseButton
          title={t('state.limited.title')}
          subtitle={t('state.limited.body')}
          statusIconDescription={t('state.icon.warning')}
        >
          <InlineLoading description={t('state.limited.waiting')} iconDescription={t('state.loadingIcon')} />
        </InlineNotification>
      );
    case 'notFound':
      return <NotFoundNotice />;
    case 'error':
      // The retry button sits under the notice: Carbon's InlineNotification takes no interactive content.
      return (
        <div className="read-state">
          <InlineNotification
            kind="error"
            lowContrast
            hideCloseButton
            role="alert"
            title={t('state.error.title')}
            subtitle={t('state.error.body')}
            statusIconDescription={t('state.icon.error')}
          />
          <Button kind="tertiary" size="sm" onClick={retry} className="read-state__retry">
            {t('state.error.retry')}
          </Button>
        </div>
      );
    case 'ok':
      return children(state.body);
  }
}
