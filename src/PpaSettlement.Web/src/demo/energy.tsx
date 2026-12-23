import { useTranslation } from 'react-i18next';
import type { Key } from '../i18n/keys';
import type { Energies } from './month';

/** One of the three energies that every chart tells apart by the same colour and name. */
export interface EnergyPart {
  /** Ends the class that sets its colour: `energy--solar`. */
  kind: 'solar' | 'top-up' | 'surplus';
  name: Key;
  wh: (energies: Energies) => number;
}

/** The three energies, in the order a chart stacks them, from its baseline up. */
export const energyParts: readonly EnergyPart[] = [
  { kind: 'solar', name: 'energy.solarUsed', wh: (halfHour) => halfHour.solarUsedWh },
  { kind: 'top-up', name: 'energy.toppedUp', wh: (halfHour) => halfHour.topUpWh },
  { kind: 'surplus', name: 'run.surplus', wh: (halfHour) => halfHour.surplusWh },
];

/** The three energies' colours, each with its name. It stands on a panel, as the chart it belongs to does. */
export function EnergyLegend() {
  const { t } = useTranslation();
  return (
    <ul className="energy-legend">
      {energyParts.map(({ kind, name }) => (
        <li key={kind}>
          <span className={`energy-legend__swatch energy--${kind}`} aria-hidden="true" />
          {t(name)}
        </li>
      ))}
    </ul>
  );
}
