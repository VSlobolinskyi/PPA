import { isId, isListOf, isMonth, isNumber, isObject, isText, isUtcInstant } from './shape';

/** One site's month totals in a run: what it consumed, its PPA share of that, and the top-up for the rest. */
export interface RunSiteItem {
  code: string;
  consumptionWh: number;
  ppaWh: number;
  topUpWh: number;
}

/** One settlement run, as `GET /t/{key}/runs/{id}` answers it. */
export interface RunItem {
  /** The run's id, a GUID. */
  id: string;
  /** The id of the run's customer, a GUID. */
  customerId: string;
  /** Written `yyyy-MM`. */
  billingMonth: string;
  createdAtUtc: string;
  generationWh: number;
  /** What no site was given (SPEC.md E6). */
  surplusWh: number;
  /** Ordered by site code. */
  sites: RunSiteItem[];
}

/** Whether a body is a settlement run. */
export const isRun = isObject<RunItem>({
  id: isId,
  customerId: isId,
  billingMonth: isMonth,
  createdAtUtc: isUtcInstant,
  generationWh: isNumber,
  surplusWh: isNumber,
  sites: isListOf(
    isObject<RunSiteItem>({ code: isText, consumptionWh: isNumber, ppaWh: isNumber, topUpWh: isNumber }),
  ),
});
