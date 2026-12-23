import { HeaderGlobalAction } from '@carbon/react';
import { Asleep, Light } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { chooseTheme } from './theme';
import { useDarkScheme } from './useDarkScheme';

/** The header's switch between light and dark: its name and its icon are the theme a press turns to. */
export function ThemeSwitch() {
  const { t } = useTranslation();
  const dark = useDarkScheme();
  const Icon = dark ? Light : Asleep;

  return (
    <HeaderGlobalAction
      aria-label={t(dark ? 'shell.theme.toLight' : 'shell.theme.toDark')}
      onClick={() => chooseTheme(dark ? 'light' : 'dark')}
    >
      <Icon size={20} />
    </HeaderGlobalAction>
  );
}
