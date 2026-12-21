import { ClickableTile } from '@carbon/react';
import { ArrowRight } from '@carbon/react/icons';
import type { MouseEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { useLinkClickHandler } from 'react-router';
import type { Key } from '../i18n/keys';
import { tenants } from '../shell/constants';
import { Page } from '../shell/Page';

type Tenant = (typeof tenants)[number];

/** Each tenant's one line on how its contract splits the output. */
const tenantLines: Record<Tenant, Key> = {
  'tenant-a': 'start.tenantA',
  'tenant-b': 'start.tenantB',
};

/** The first screen: what the service does, and the two tenants to choose from. */
export function StartScreen() {
  const { t } = useTranslation();

  return (
    <Page footer={false}>
      <h1 className="page__title">{t('start.title')}</h1>
      <div className="start__intro">
        <p>{t('start.introService')}</p>
        <p>{t('start.introTenants')}</p>
      </div>
      <h2 className="start__heading">{t('start.chooseTenant')}</h2>
      <ul className="start__tenants">
        {tenants.map((tenant) => (
          <li key={tenant}>
            <TenantTile tenant={tenant} />
          </li>
        ))}
      </ul>
      <p className="start__synthetic">{t('shell.synthetic')}</p>
    </Page>
  );
}

/** A tenant's tile: a link to its customers, followed in the page with no reload. */
function TenantTile({ tenant }: { tenant: Tenant }) {
  const { t } = useTranslation();
  const to = `/t/${tenant}/customers`;
  const follow = useLinkClickHandler(to);

  return (
    <ClickableTile
      href={to}
      onClick={(event) => {
        if (event.type === 'click') {
          follow(event as MouseEvent<HTMLAnchorElement>);
        }
      }}
      renderIcon={ArrowRight}
      className="start__tenant"
    >
      <span className="start__tenant-name">{tenant}</span>
      <span className="start__tenant-line">{t(tenantLines[tenant])}</span>
    </ClickableTile>
  );
}
