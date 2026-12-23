import type { Language } from '../i18n';
import type { Key } from '../i18n/keys';

/**
 * The product's name. It is not a text key: it stays in Latin script in both languages, as a name, not a phrase to
 * translate.
 */
export const productName = 'PPA settlement';

/** Who made the site. It is not a text key: the name reads the same in both languages. */
export const authorName = 'Vitalii Slobolinskyi';

/** The site's links out of it. LinkedIn's name is not a text key: it reads the same in both languages. */
export const outsideLinks = {
  portfolio: { href: 'https://slobolinskyi.vercel.app', name: 'shell.links.portfolio' },
  code: { href: 'https://github.com/VSlobolinskyi/PPA', name: 'shell.links.code' },
  specification: {
    href: 'https://github.com/VSlobolinskyi/PPA/blob/main/SPEC.md',
    name: 'shell.links.specification',
  },
  linkedIn: { href: 'https://www.linkedin.com/in/vitalii-slobolinskyi-5a0973184/', name: 'LinkedIn' },
} as const;

/** The footer's links, in its order. */
export const footerLinks: readonly { href: string; name: Key }[] = [
  outsideLinks.portfolio,
  outsideLinks.code,
  outsideLinks.specification,
];

/**
 * The language switch's labels. They are not text keys: each language is labelled with its own name, so a reader finds
 * theirs whichever language the page is showing.
 */
export const languageLabels: Record<Language, string> = {
  en: 'EN',
  ja: '日本語',
};

/** The units of energy: the first of every figure, the second of one half-hour's. They read the same in both languages. */
export const kwhUnit = 'kWh';
export const whUnit = 'Wh';

/** The demo's two retailers, each a tenant of the service. No API route lists them, so the page holds its own list. */
export const retailers = [
  { tenant: 'tenant-a', name: 'retailer.a' },
  { tenant: 'tenant-b', name: 'retailer.b' },
] as const satisfies readonly { tenant: string; name: Key }[];

export type Tenant = (typeof retailers)[number]['tenant'];

/** The month a customer's invoices open on: the one the demo's data fills, so the first list a reader sees has rows. */
export const openingMonth = '2026-11';
