import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import type { Key } from './keys';
import en from './locales/en.json';
import ja from './locales/ja.json';

/** The page's two languages. */
export const languages = ['en', 'ja'] as const;
export type Language = (typeof languages)[number];

/** Each language's text, bundled with the page: no request is made for it. */
export const payloads: Record<Language, Record<Key, string>> = { en, ja };

declare module 'i18next' {
  interface CustomTypeOptions {
    defaultNS: 'translation';
    resources: { translation: Record<Key, string> };
    keySeparator: false;
    nsSeparator: false;
  }
}

void i18n.use(initReactI18next).init({
  resources: {
    en: { translation: payloads.en },
    ja: { translation: payloads.ja },
  },
  lng: 'en',
  // No fallback: a language shows its own text or its key, never the other language's text.
  fallbackLng: false,
  supportedLngs: languages,
  // The keys are flat, with dots in their names.
  keySeparator: false,
  nsSeparator: false,
  // React escapes what it renders.
  interpolation: { escapeValue: false },
  // The resources are bundled, so the instance is ready when this module has run.
  initAsync: false,
});

export default i18n;
