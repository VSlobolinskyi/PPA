import { Button } from '@carbon/react';
import { ArrowRight } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { DayChart } from '../demo/DayChart';
import { dateOf, halfHours, halfHoursOfDay, readingCount, taxLostByLine } from '../demo/month';
import { useFormats } from '../format/useFormats';
import type { Key } from '../i18n/keys';
import { customersPath, demoPath } from '../routes/paths';
import { Band } from '../shell/Band';
import { retailers, type Tenant } from '../shell/constants';
import { Page } from '../shell/Page';
import { PageLink } from '../shell/PageLink';

/** The day the chart shows, in the middle of the month: solar at dawn, a surplus at noon and none at night. */
const chartDay = 15;
const chartDate = dateOf(chartDay);
const chartHalfHours = halfHoursOfDay(chartDay);

const path: readonly { title: Key; body: Key }[] = [
  { title: 'home.path.readings.title', body: 'home.path.readings.body' },
  { title: 'home.path.settlement.title', body: 'home.path.settlement.body' },
  { title: 'home.path.draft.title', body: 'home.path.draft.body' },
  { title: 'home.path.approval.title', body: 'home.path.approval.body' },
  { title: 'home.path.issued.title', body: 'home.path.issued.body' },
];

/** How each retailer's contract shares the solar. */
const terms: Record<Tenant, { title: Key; body: Key }> = {
  'tenant-a': { title: 'sharing.byDemand', body: 'home.retailers.byDemand' },
  'tenant-b': { title: 'sharing.fixed', body: 'home.retailers.fixed' },
};

/**
 * The first page: what the service does, one day of the demo month, why the work is hard, and the two retailers whose
 * data the demo opens. It sends no request: its figures come from the demo month's file.
 */
export function HomeScreen() {
  const { t } = useTranslation();
  const format = useFormats();

  const figures = [
    { value: format.count(halfHours.length), text: t('home.figures.halfHours') },
    { value: format.count(readingCount), text: t('home.figures.readings') },
    { value: t('home.figures.lostValue'), text: t('home.figures.lost') },
    { value: t('home.figures.itemsValue'), text: t('home.figures.items') },
  ];

  const reasons = [
    { title: t('home.why.match.title'), body: t('home.why.match.body') },
    {
      title: t('home.why.errors.title'),
      body: t('home.why.errors.body', { difference: format.yen(taxLostByLine) }),
    },
    { title: t('home.why.outlive.title'), body: t('home.why.outlive.body') },
  ];

  return (
    <Page bands>
      <Band tint className="home__hero">
        <div>
          <p className="site__kicker">{t('home.kicker')}</p>
          <h1 className="site__title">{t('home.title')}</h1>
          <p className="site__lead">{t('home.lead')}</p>
          <div className="site__actions">
            <Button as={Link} to={demoPath} renderIcon={ArrowRight}>
              {t('shell.openDemo')}
            </Button>
            <Button as={Link} to="/how-it-works" kind="tertiary">
              {t('home.seeHow')}
            </Button>
          </div>
        </div>
        <div className="page__panel home__chart">
          <div className="home__chart-head">
            <h2 className="home__chart-title">{t('home.chart.title')}</h2>
            <p className="home__chart-day">{t('home.chart.subtitle', { date: format.date(chartDate) })}</p>
          </div>
          <DayChart date={chartDate} halfHours={chartHalfHours} />
        </div>
      </Band>

      <Band className="home__figures">
        <ul>
          {figures.map(({ value, text }) => (
            <li key={text}>
              <p className="home__figure">{value}</p>
              <p className="home__figure-text site__phrases">{text}</p>
            </li>
          ))}
        </ul>
      </Band>

      <Band className="site__section">
        <h2 className="site__heading">{t('home.path.title')}</h2>
        <ol className="home__path">
          {path.map(({ title, body }) => (
            <li key={title}>
              <h3 className="home__step">{t(title)}</h3>
              <p className="home__step-text site__phrases">{t(body)}</p>
            </li>
          ))}
        </ol>
      </Band>

      <Band className="site__section">
        <h2 className="site__heading">{t('home.why.title')}</h2>
        <ul className="site__cards site__cards--three">
          {reasons.map(({ title, body }) => (
            <li key={title} className="site__card">
              <h3 className="site__card-title">{title}</h3>
              <p className="site__card-text">{body}</p>
            </li>
          ))}
        </ul>
      </Band>

      <Band className="site__section">
        <h2 className="site__heading">{t('home.retailers.title')}</h2>
        <ul className="site__cards">
          {retailers.map(({ tenant, name }) => (
            <li key={tenant} className="site__card">
              <p id={`home-${tenant}`} className="site__card-label">
                {t(name)}
              </p>
              <h3 className="site__card-title">{t(terms[tenant].title)}</h3>
              <p className="site__card-text">{t(terms[tenant].body)}</p>
              {/* Both links read the same, so each is named with its retailer too. */}
              <PageLink
                to={customersPath(tenant)}
                className="page__link"
                aria-labelledby={`home-${tenant}-link home-${tenant}`}
              >
                <span id={`home-${tenant}-link`}>{t('home.retailers.open')}</span>
                <ArrowRight aria-hidden="true" />
              </PageLink>
            </li>
          ))}
        </ul>
      </Band>
    </Page>
  );
}
