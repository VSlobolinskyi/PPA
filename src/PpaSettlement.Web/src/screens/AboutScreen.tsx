import { Button } from '@carbon/react';
import { ArrowRight, ArrowUpRight } from '@carbon/react/icons';
import { Fragment } from 'react';
import { useTranslation } from 'react-i18next';
import { BarRows } from '../chart/BarRows';
import { ChartTable } from '../chart/ChartTable';
import { useFormats } from '../format/useFormats';
import type { Key } from '../i18n/keys';
import { Band } from '../shell/Band';
import { authorName, outsideLinks } from '../shell/constants';
import { Page } from '../shell/Page';
import { counts } from './aboutCounts';

/** The kinds of the service's tests, the most first. */
const kinds: readonly { name: Key; tests: number }[] = [
  { name: 'about.tests.integration', tests: counts.service.integration },
  { name: 'about.tests.unit', tests: counts.service.unit },
  { name: 'about.tests.generated', tests: counts.service.generated },
  { name: 'about.tests.worked', tests: counts.service.worked },
];

/** What the site runs on, in the order a request goes. The products' names read the same in both languages. */
const parts: readonly { where: Key; name: Key; madeWith: string }[] = [
  { where: 'about.runs.browser', name: 'about.runs.site', madeWith: 'React, TypeScript, Carbon' },
  { where: 'about.runs.region', name: 'about.runs.api', madeWith: '.NET 10, ASP.NET Core' },
  { where: 'about.runs.region', name: 'about.runs.database', madeWith: 'Azure SQL, EF Core' },
];

const leftOut: readonly Key[] = [
  'about.leftOut.contracts',
  'about.leftOut.prices',
  'about.leftOut.charges',
  'about.leftOut.readings',
  'about.leftOut.signIn',
];

/** What the project is, who decided and who wrote it, what it runs on, and what it leaves out. It sends no request. */
export function AboutScreen() {
  const { t } = useTranslation();

  return (
    <Page bands>
      <Band className="about__top">
        <p className="site__kicker">{t('shell.nav.about')}</p>
        <h1 className="site__title">{t('about.title')}</h1>
        <p className="site__lead">{t('about.lead')}</p>
      </Band>

      <Band className="site__section about__pair">
        <div>
          <h2 className="site__heading">{t('about.built.title')}</h2>
          <p className="about__text">{t('about.built.who')}</p>
          <p className="about__text">{t('about.built.specification', { rules: counts.rules })}</p>
          <div className="site__actions">
            <OutsideButton href={outsideLinks.specification.href} text={t('about.built.read')} />
            <OutsideButton href={outsideLinks.code.href} text={t(outsideLinks.code.name)} second />
          </div>
        </div>
        <Tests />
      </Band>

      <Band className="site__section">
        <h2 className="site__heading">{t('about.runs.title')}</h2>
        <div className="page__panel about__panel">
          <ul className="about__parts">
            {parts.map(({ where, name, madeWith }, index) => (
              <Fragment key={name}>
                {index > 0 && (
                  <li className="about__arrow" aria-hidden="true">
                    <ArrowRight size={24} />
                  </li>
                )}
                <li className="about__part">
                  <p className="site__card-label">{t(where)}</p>
                  <h3 className="about__part-name">{t(name)}</h3>
                  <p className="about__made-with">{madeWith}</p>
                </li>
              </Fragment>
            ))}
          </ul>
          <p className="about__hint">{t('about.runs.hint')}</p>
        </div>
      </Band>

      <Band className="site__section about__pair about__pair--last">
        <div>
          <h2 className="site__heading">{t('about.leftOut.title')}</h2>
          <p className="about__text">{t('about.leftOut.body')}</p>
          <ul className="about__left-out">
            {leftOut.map((item) => (
              <li key={item}>{t(item)}</li>
            ))}
          </ul>
        </div>
        <div className="page__panel about__panel">
          <p className="site__card-label">{t('about.madeBy.label')}</p>
          <h2 className="site__card-title">{authorName}</h2>
          <p className="site__card-text">{t('about.madeBy.body')}</p>
          <div className="site__actions">
            <OutsideButton href={outsideLinks.portfolio.href} text={t(outsideLinks.portfolio.name)} />
            <OutsideButton href={outsideLinks.linkedIn.href} text={outsideLinks.linkedIn.name} second />
          </div>
        </div>
      </Band>
    </Page>
  );
}

/** How many tests check the service, by kind, and how many more check the site, at the release they were counted at. */
function Tests() {
  const { t } = useTranslation();
  const format = useFormats();
  const total = kinds.reduce((sum, { tests }) => sum + tests, 0);

  return (
    <div className="page__panel about__panel about__tests">
      <h3 className="about__tests-title">{t('about.tests.title', { total: format.count(total) })}</h3>
      <BarRows
        label={t('about.tests.chart')}
        max={Math.max(...kinds.map(({ tests }) => tests))}
        rows={kinds.map(({ name, tests }) => ({
          name: t(name),
          parts: [{ value: tests }],
          figure: format.count(tests),
        }))}
      />
      <ChartTable
        caption={t('about.tests.table')}
        columns={[t('about.tests.kind'), t('about.tests.number')]}
        rows={kinds.map(({ name, tests }) => ({ name: t(name), figures: [format.count(tests)] }))}
      />
      <p className="about__hint">
        {t('about.tests.hint', {
          version: counts.version,
          page: format.count(counts.page),
          browser: format.count(counts.browser),
        })}
      </p>
    </div>
  );
}

interface OutsideButtonProps {
  href: string;
  text: string;
  /** Whether it stands second to the button before it. */
  second?: boolean;
}

/** A button that leads out of the site, in a new tab, and says so to a screen reader. */
function OutsideButton({ href, text, second = false }: OutsideButtonProps) {
  const { t } = useTranslation();
  return (
    <Button
      href={href}
      target="_blank"
      rel="noopener noreferrer"
      kind={second ? 'tertiary' : 'primary'}
      renderIcon={ArrowUpRight}
    >
      {text} <span className="cds--visually-hidden">{t('shell.newTab')}</span>
    </Button>
  );
}
