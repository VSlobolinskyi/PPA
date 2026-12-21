import { useTranslation } from 'react-i18next';
import { formats, type Formats } from './format';

/** The formats of the language on screen. */
export function useFormats(): Formats {
  const { i18n } = useTranslation();
  return i18n.language === 'ja' ? formats.ja : formats.en;
}
