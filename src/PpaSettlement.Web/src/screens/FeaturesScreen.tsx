import { Button } from '@carbon/react';
import { ArrowRight, Checkmark } from '@carbon/react/icons';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { approvedAtUtc } from '../demo/approval';
import { billingMonth, byDemand, byFixedShares, correctionYen, halfHours, numberAtEnd } from '../demo/month';
import { useFormats } from '../format/useFormats';
import type { Key } from '../i18n/keys';
import { demoPath } from '../routes/paths';
import { Band } from '../shell/Band';
import { kwhUnit, retailers } from '../shell/constants';
import { Page } from '../shell/Page';
import { PageTable, type PageRow } from '../shell/PageTable';
import { InvoiceStatusTag } from './InvoiceStatusTags';

/** The six items of a qualified invoice, SPEC.md rule I2, in its order. */
const qualifiedItems: readonly Key[] = [
  'features.qualified.seller',
  'features.qualified.period',
  'features.qualified.supply',
  'features.qualified.totals',
  'features.qualified.tax',
  'features.qualified.buyer',
];

const problems: readonly { problem: Key; answer: Key }[] = [
  { problem: 'features.problems.monthly.problem', answer: 'features.problems.monthly.answer' },
  { problem: 'features.problems.rounding.problem', answer: 'features.problems.rounding.answer' },
  { problem: 'features.problems.tax.problem', answer: 'features.problems.tax.answer' },
  { problem: 'features.problems.edited.problem', answer: 'features.problems.edited.answer' },
  { problem: 'features.problems.unexplained.problem', answer: 'features.problems.unexplained.answer' },
];

const details: readonly { title: Key; body: Key }[] = [
  { title: 'features.details.missing.title', body: 'features.details.missing.body' },
  { title: 'features.details.surplus.title', body: 'features.details.surplus.body' },
  { title: 'features.details.languages.title', body: 'features.details.languages.body' },
  { title: 'features.details.settings.title', body: 'features.details.settings.body' },
];

/**
 * What a business gets from the service: six claims, each beside a piece of the demo month or of the service's rules,
 * then what usually goes wrong, and the finer points. It sends no request.
 */
export function FeaturesScreen() {
  const { t } = useTranslation();

  return (
    <Page bands>
      <Band className="features__top">
        <p className="site__kicker">{t('shell.nav.features')}</p>
        <h1 className="site__title">{t('features.title')}</h1>
        <p className="site__lead">{t('features.lead')}</p>
      </Band>

      <Band>
        <Claim title="features.trace.title" body="features.trace.body">
          <Trace />
        </Claim>
        <Claim title="features.terms.title" body="features.terms.body" hint={t('features.terms.hint')} id="features-terms">
          <Terms labelledBy="features-terms" />
        </Claim>
        <Corrections />
        <Claim title="features.approval.title" body="features.approval.body" hint={t('features.approval.hint')}>
          <Approval />
        </Claim>
        <Claim title="features.qualified.title" body="features.qualified.body" hint={t('features.qualified.hint')}>
          <ul className="features__items">
            {qualifiedItems.map((item) => (
              <li key={item}>
                <Checkmark size={20} aria-hidden="true" />
                <span>{t(item)}</span>
              </li>
            ))}
          </ul>
        </Claim>
        <Claim title="features.separate.title" body="features.separate.body" hint={t('features.separate.hint')}>
          <ul className="features__apart">
            {retailers.map(({ tenant, name }) => (
              <li key={tenant}>
                <p className="site__card-label">{t(name)}</p>
                <p>{t('features.separate.records')}</p>
              </li>
            ))}
          </ul>
        </Claim>
      </Band>

      <Band className="site__section">
        <h2 id="features-problems" className="site__heading">
          {t('features.problems.title')}
        </h2>
        <PageTable
          labelledBy="features-problems"
          className="features__problems"
          columns={[
            { key: 'problem', header: t('features.problems.spreadsheet') },
            { key: 'answer', header: t('features.problems.here') },
          ]}
          rows={problems.map(({ problem, answer }) => ({
            id: problem,
            cells: { problem: t(problem), answer: t(answer) },
          }))}
        />
      </Band>

      <Band className="site__section">
        <h2 className="site__heading">{t('features.details.title')}</h2>
        <ul className="site__cards site__cards--four">
          {details.map(({ title, body }) => (
            <li key={title} className="site__card">
              <h3 className="site__card-title">{t(title)}</h3>
              <p className="site__card-text">{t(body)}</p>
            </li>
          ))}
        </ul>
      </Band>

      <Band tint className="features__closing">
        <h2 className="features__closing-title">{t('features.closing')}</h2>
        <div className="site__actions">
          <Button as={Link} to={demoPath} renderIcon={ArrowRight}>
            {t('shell.openDemo')}
          </Button>
        </div>
      </Band>
    </Page>
  );
}

interface ClaimProps {
  title: Key;
  body: Key;
  /** The small text under the evidence. */
  hint?: string;
  /** The heading's id, where it names the evidence's table. */
  id?: string;
  /** The evidence, on a panel beside the claim: at its right and its left in turn, and under it on a narrow screen. */
  children: ReactNode;
}

function Claim({ title, body, hint, id, children }: ClaimProps) {
  const { t } = useTranslation();
  return (
    <div className="features__claim">
      <div>
        <h2 id={id} className="features__claim-title">
          {t(title)}
        </h2>
        <p className="features__claim-text">{t(body)}</p>
      </div>
      <div className="page__panel features__evidence">
        {children}
        {hint !== undefined && <p className="features__hint">{hint}</p>}
      </div>
    </div>
  );
}

/** From the invoice's total down to a half-hour: the total, its first line of solar, that line's energy, and its parts. */
function Trace() {
  const { t } = useTranslation();
  const format = useFormats();
  const { lines, totalYen } = byDemand.invoice;
  const line = lines.find(({ kind }) => kind === 'Ppa')!;
  const energy = `${format.kwh(line.energyWh)} ${kwhUnit}`;

  const steps = [
    { figure: format.yen(totalYen), text: t('features.trace.total') },
    {
      figure: format.yen(line.amountYen),
      text: t('features.trace.line', {
        site: t('site.name', { number: numberAtEnd(line.siteCode) }),
        energy,
        price: format.unitPrice(line.unitPriceYenPerKwh),
      }),
    },
    { figure: energy, text: t('features.trace.sum', { halfHours: format.count(halfHours.length) }) },
    { figure: t('features.trace.halfHour'), text: t('features.trace.halfHourBody') },
  ];

  return (
    <ol className="features__trace">
      {steps.map(({ figure, text }) => (
        <li key={text}>
          <strong>{figure}</strong>
          <span>{text}</span>
        </li>
      ))}
    </ol>
  );
}

type TermsColumn = 'site' | 'byDemand' | 'fixed';

/** The month under each retailer's contract: every site's solar, and what was left over. */
function Terms({ labelledBy }: { labelledBy: string }) {
  const { t } = useTranslation();
  const format = useFormats();

  const rows = byDemand.sites.map(
    ({ code, ppaWh }): PageRow<TermsColumn> => ({
      id: code,
      cells: {
        site: t('site.name', { number: numberAtEnd(code) }),
        byDemand: format.kwh(ppaWh),
        fixed: format.kwh(byFixedShares.sites.find((site) => site.code === code)!.ppaWh),
      },
    }),
  );

  return (
    <PageTable
      labelledBy={labelledBy}
      className="features__terms"
      columns={[
        { key: 'site', header: t('features.terms.month', { month: format.month(billingMonth) }) },
        { key: 'byDemand', header: t('sharing.byDemand'), className: 'page__figure' },
        { key: 'fixed', header: t('sharing.fixed'), className: 'page__figure' },
      ]}
      rows={[
        ...rows,
        {
          id: 'surplus',
          className: 'features__terms-surplus',
          cells: {
            site: t('run.surplus'),
            byDemand: format.kwh(byDemand.surplusWh),
            fixed: format.kwh(byFixedShares.surplusWh),
          },
        },
      ]}
    />
  );
}

/** The month's two invoices: the first, struck out, and the one that corrects it. */
function Corrections() {
  const { t } = useTranslation();
  const format = useFormats();
  const { number, totalYen, corrects } = byDemand.invoice;

  return (
    <Claim
      title="features.corrections.title"
      body="features.corrections.body"
      hint={t('features.corrections.hint', { difference: format.yen(correctionYen) })}
    >
      <div className="features__chain">
        <div>
          <p className="site__card-label">{t('features.corrections.first', { number: numberAtEnd(corrects.number) })}</p>
          <p className="features__total features__total--old">
            <s>{format.yen(corrects.totalYen)}</s>
          </p>
          <InvoiceStatusTag status="superseded" />
        </div>
        <ArrowRight size={24} aria-hidden="true" />
        <div>
          <p className="site__card-label site__phrases">{t('features.corrections.second', { number: numberAtEnd(number) })}</p>
          <p className="features__total">{format.yen(totalYen)}</p>
          <InvoiceStatusTag status="current" />
        </div>
      </div>
    </Claim>
  );
}

/** The current invoice's way from a draft to issued, with who approved it and when. */
function Approval() {
  const { t } = useTranslation();
  const format = useFormats();

  return (
    <dl className="features__facts">
      <dt>{t('invoices.status')}</dt>
      <dd className="features__status">
        <InvoiceStatusTag status="draft" />
        <ArrowRight aria-hidden="true" />
        <InvoiceStatusTag status="issued" />
      </dd>
      <dt>{t('invoice.approvedBy')}</dt>
      <dd>{byDemand.invoice.approvedBy}</dd>
      <dt>{t('invoice.approvedAt')}</dt>
      <dd className="site__phrases">{t('invoice.jstTime', { time: format.jstTime(approvedAtUtc) })}</dd>
    </dl>
  );
}
