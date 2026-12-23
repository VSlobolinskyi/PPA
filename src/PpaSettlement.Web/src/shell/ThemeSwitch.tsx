import { HeaderGlobalAction } from '@carbon/react';
import { Asleep, Light } from '@carbon/react/icons';
import { useTranslation } from 'react-i18next';
import { chooseTheme } from './theme';
import { useDarkScheme } from './useDarkScheme';

/** What a press of the switch turns to: its words, its icon and the press itself. */
function useThemeSwitch() {
  const { t } = useTranslation();
  const dark = useDarkScheme();
  return {
    label: t(dark ? 'shell.theme.toLight' : 'shell.theme.toDark'),
    Icon: dark ? Light : Asleep,
    press: () => chooseTheme(dark ? 'light' : 'dark'),
  };
}

/** The header's switch between light and dark: an icon, whose name says what a press does. */
export function ThemeSwitch() {
  const { label, Icon, press } = useThemeSwitch();
  return (
    <HeaderGlobalAction aria-label={label} onClick={press}>
      <Icon size={20} />
    </HeaderGlobalAction>
  );
}

/** The same switch as a row of the menu, its words beside its icon. */
export function ThemeMenuItem() {
  const { label, Icon, press } = useThemeSwitch();
  return (
    <button type="button" className="site-menu__theme" onClick={press}>
      <span>{label}</span>
      <Icon size={20} aria-hidden="true" />
    </button>
  );
}
