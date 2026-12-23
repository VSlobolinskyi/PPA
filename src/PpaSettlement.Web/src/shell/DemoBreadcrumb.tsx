import { Breadcrumb, BreadcrumbItem } from '@carbon/react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import type { Key } from '../i18n/keys';
import { customersPath, demoPath } from '../routes/paths';
import { retailers } from './constants';

/** The retailers' names, by tenant. A map, since a path can name any tenant, `constructor` too. */
const retailerNames = new Map<string, Key>(retailers.map(({ tenant, name }) => [tenant, name]));

export interface DemoBreadcrumbProps {
  tenant: string;
  className?: string;
  /** The steps after the retailer's; without them the retailer's own screen is the one being read. */
  children?: ReactNode;
}

/**
 * The way back from a screen of the demo: the demo, the retailer, then the screen's own steps. A tenant that is neither
 * retailer goes by its key, until the API's answer turns its screen to not found.
 */
export function DemoBreadcrumb({ tenant, className, children }: DemoBreadcrumbProps) {
  const { t } = useTranslation();
  const name = retailerNames.get(tenant);
  const retailer = name === undefined ? tenant : t(name);

  return (
    <Breadcrumb aria-label={t('customers.breadcrumb')} noTrailingSlash className={className}>
      <BreadcrumbItem>
        <Link to={demoPath}>{t('demo.breadcrumb')}</Link>
      </BreadcrumbItem>
      {children === undefined ? (
        <BreadcrumbItem isCurrentPage>{retailer}</BreadcrumbItem>
      ) : (
        <BreadcrumbItem>
          <Link to={customersPath(tenant)}>{retailer}</Link>
        </BreadcrumbItem>
      )}
      {children}
    </Breadcrumb>
  );
}
