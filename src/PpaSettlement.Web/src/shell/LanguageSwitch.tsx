import { ContentSwitcher, Switch } from '@carbon/react';
import { useTranslation } from 'react-i18next';
import { chooseLanguage, languages, type Language } from '../i18n';
import { languageLabels } from './constants';

function isLanguage(value: unknown): value is Language {
  return (languages as readonly unknown[]).includes(value);
}

/**
 * The switch between English and Japanese. It changes the language at once: what is on screen renders again in the
 * other language, with no reload and no new request. The choice is kept for the next visit.
 */
export function LanguageSwitch() {
  const { t, i18n } = useTranslation();
  const selectedIndex = Math.max(0, languages.indexOf(i18n.language as Language));

  return (
    <ContentSwitcher
      className="page__language"
      size="sm"
      aria-label={t('shell.languageSwitch')}
      selectedIndex={selectedIndex}
      onChange={({ name }) => {
        if (isLanguage(name)) {
          void chooseLanguage(name);
        }
      }}
    >
      {languages.map((language) => (
        <Switch key={language} name={language} text={languageLabels[language]} lang={language} />
      ))}
    </ContentSwitcher>
  );
}
