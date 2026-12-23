import type { Language } from '../i18n';
import type { Key } from '../i18n/keys';

/**
 * The product's name. It is not a text key: it stays in Latin script in both languages, as a name, not a phrase to
 * translate.
 */
export const productName = 'PPA settlement';

/** Who made the site. It is not a text key: the name reads the same in both languages. */
export const authorName = 'Vitalii Slobolinskyi';

/** The footer's links out of the site. */
export const siteLinks: readonly { href: string; name: Key }[] = [
  { href: 'https://slobolinskyi.vercel.app', name: 'shell.links.portfolio' },
  { href: 'https://github.com/VSlobolinskyi/PPA', name: 'shell.links.code' },
  { href: 'https://github.com/VSlobolinskyi/PPA/blob/main/SPEC.md', name: 'shell.links.specification' },
];

/**
 * The language switch's labels. They are not text keys: each language is labelled with its own name, so a reader finds
 * theirs whichever language the page is showing.
 */
export const languageLabels: Record<Language, string> = {
  en: 'EN',
  ja: '日本語',
};

/** The unit of every energy figure. It is not a text key: it reads the same in both languages. */
export const kwhUnit = 'kWh';

/** The tenants the start screen offers, in order. No API route lists them, so the page holds its own list. */
export const tenants = ['tenant-a', 'tenant-b'] as const;

/** The month a customer's invoices open on: the one the demo's data fills, so the first list a reader sees has rows. */
export const openingMonth = '2026-11';
