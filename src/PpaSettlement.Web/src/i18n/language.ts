import type { Language } from '.';

/** Where the reader's choice of language is kept between visits. The language is never in the URL. */
export const languageStorageKey = 'ppa-settlement.language';

/** The language a stored value names, if it names one of the page's two. */
function asLanguage(value: string | null | undefined): Language | undefined {
  return value === 'en' || value === 'ja' ? value : undefined;
}

/** The reader's earlier choice, if the browser's storage holds one and can be read at all. */
function storedLanguage(): Language | undefined {
  try {
    return asLanguage(window.localStorage.getItem(languageStorageKey));
  } catch {
    return undefined; // Storage blocked: the page starts from the browser's language instead.
  }
}

/** The browser's language as one of the page's: Japanese for any `ja` tag, English for everything else. */
function browserLanguage(): Language {
  const tag = typeof navigator === 'undefined' ? '' : (navigator.language ?? '');
  return /^ja(-|$)/i.test(tag) ? 'ja' : 'en';
}

/** The language a visit starts in: the reader's earlier choice, else the browser's language. */
export function initialLanguage(): Language {
  return storedLanguage() ?? browserLanguage();
}

/** Keeps the reader's choice for the next visit, where the browser allows it; a blocked storage only loses that. */
export function storeLanguage(language: Language): void {
  try {
    window.localStorage.setItem(languageStorageKey, language);
  } catch {
    // Storage blocked: the choice holds for this visit, in memory.
  }
}
