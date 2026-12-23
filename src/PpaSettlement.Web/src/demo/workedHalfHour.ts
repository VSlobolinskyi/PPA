/**
 * The half-hour that How it works shares out, first by demand and then by fixed percentages. What the meters read is
 * SPEC.md section 9.1's worked example, and the percentages are section 9.2's ratios. Everything after that is worked
 * out here by rules E2 to E7, in whole numbers as the service does it. Energy is in whole Wh.
 */
export const workedHalfHour = {
  from: '12:00',
  to: '12:30',
  generationWh: 1000,
  sites: [
    { code: 'S01', consumptionWh: 400, fixedPercent: 50 },
    { code: 'S02', consumptionWh: 700, fixedPercent: 30 },
    { code: 'S03', consumptionWh: 200, fixedPercent: 20 },
  ],
} as const;

/** One site's way from its part of the plant's output to what it is given. */
export interface SiteShare {
  code: string;
  consumptionWh: number;
  /** What it is entitled to, before any rounding. */
  exactWh: number;
  /** The same with its fraction dropped. */
  wholeWh: number;
  /** What it is given of the Wh the dropped fractions leave: 1 or 0. */
  leftoverWh: number;
  /** What it uses of its share: never more than it consumed (rule E5). */
  solarWh: number;
  /** What it was given and did not use, which is surplus and goes to no other site (rule E6). */
  unusedWh: number;
  /** The rest of its consumption, which the retailer supplies (rule E7). */
  topUpWh: number;
}

export interface SharedHalfHour {
  sites: SiteShare[];
  /** What the sites did not use. */
  surplusWh: number;
}

interface Weighted {
  code: string;
  consumptionWh: number;
  /** The site's part of the output is its weight over all the sites' weights. */
  weight: number;
}

/** Shares `generationWh` in proportion to the weights: entitle, make whole by the largest remainder, cap (rule E1). */
export function share(generationWh: number, sites: readonly Weighted[]): SharedHalfHour {
  const weights = sites.reduce((sum, { weight }) => sum + weight, 0);
  const wholes = sites.map(({ weight }) => Math.floor((generationWh * weight) / weights));
  const left = generationWh - wholes.reduce((sum, whole) => sum + whole, 0);
  // The largest remainders first, compared as whole numbers; of two alike, the lower code (rule E4).
  const receivers = sites
    .map(({ code, weight }) => ({ code, remainder: (generationWh * weight) % weights }))
    .sort((a, b) => b.remainder - a.remainder || (a.code < b.code ? -1 : 1))
    .slice(0, left)
    .map(({ code }) => code);

  const shares = sites.map(({ code, consumptionWh, weight }, index): SiteShare => {
    const wholeWh = wholes[index]!;
    const leftoverWh = receivers.includes(code) ? 1 : 0;
    const givenWh = wholeWh + leftoverWh;
    const solarWh = Math.min(givenWh, consumptionWh);
    return {
      code,
      consumptionWh,
      exactWh: (generationWh * weight) / weights,
      wholeWh,
      leftoverWh,
      solarWh,
      unusedWh: givenWh - solarWh,
      topUpWh: consumptionWh - solarWh,
    };
  });
  return { sites: shares, surplusWh: shares.reduce((sum, { unusedWh }) => sum + unusedWh, 0) };
}

const { generationWh, sites } = workedHalfHour;

/** The half-hour shared by demand (rule E2). */
export const sharedByDemand = share(
  generationWh,
  sites.map(({ code, consumptionWh }) => ({ code, consumptionWh, weight: consumptionWh })),
);

/** The same half-hour shared by the fixed percentages (rule E3), which leave no fraction to round here. */
export const sharedByPercent = share(
  generationWh,
  sites.map(({ code, consumptionWh, fixedPercent }) => ({ code, consumptionWh, weight: fixedPercent })),
);
