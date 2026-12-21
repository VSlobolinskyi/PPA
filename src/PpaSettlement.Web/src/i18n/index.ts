import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import type { Key } from './keys';
import { initialLanguage, storeLanguage } from './language';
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

// `<html lang>` follows the language on screen, so a screen reader and the browser's fonts read the text as written.
i18n.on('languageChanged', (language) => {
  document.documentElement.lang = language;
});

void i18n.use(initReactI18next).init({
  resources: {
    en: { translation: payloads.en },
    ja: { translation: payloads.ja },
  },
  lng: initialLanguage(),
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

/**
 * The reader's choice of language: shown at once, with no reload and no new request, and kept for the next visit where
 * the browser's storage allows it.
 */
export function chooseLanguage(language: Language): Promise<unknown> {
  storeLanguage(language);
  return i18n.changeLanguage(language);
}

export default i18n;
