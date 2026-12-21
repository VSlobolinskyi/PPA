import { isGuid } from '../routes/paths';
import type { ApiRead } from './useApiRead';

/** Whether a value from the API's JSON is what the page expects there. */
export type Check<T> = (value: unknown) => value is T;

export const isText: Check<string> = (value) => typeof value === 'string';

export const isNumber: Check<number> = (value) => typeof value === 'number';

/** A record's id, a GUID: the page puts it in the path of a link. */
export function isId(value: unknown): value is string {
  return isText(value) && isGuid(value);
}

/** A date written `yyyy-MM-dd`. */
export function isDate(value: unknown): value is string {
  return isText(value) && /^\d{4}-\d{2}-\d{2}$/.test(value) && !Number.isNaN(Date.parse(value));
}

/** A month written `yyyy-MM`. */
export function isMonth(value: unknown): value is string {
  return isText(value) && /^\d{4}-\d{2}$/.test(value) && !Number.isNaN(Date.parse(value));
}

/** An instant in UTC, marked so by its `Z`: without the mark a browser would read it in the reader's own zone. */
export function isUtcInstant(value: unknown): value is string {
  return isText(value) && /^\d{4}-\d{2}-\d{2}T.+Z$/.test(value) && !Number.isNaN(Date.parse(value));
}

/** One of the values listed. */
export function isOneOf<const T extends string>(...values: T[]): Check<T> {
  return (value): value is T => values.some((listed) => listed === value);
}

export function isNullOr<T>(check: Check<T>): Check<T | null> {
  return (value): value is T | null => value === null || check(value);
}

export function isListOf<T>(check: Check<T>): Check<T[]> {
  return (value): value is T[] => Array.isArray(value) && value.every(check);
}

/** An object whose fields each pass their check. The type makes every field of `T` have one. */
export function isObject<T extends object>(fields: { [K in keyof T]-?: Check<T[K]> }): Check<T> {
  const checks = Object.entries<Check<unknown>>(fields);
  return (value): value is T =>
    typeof value === 'object' &&
    value !== null &&
    checks.every(([name, check]) => check((value as Record<string, unknown>)[name]));
}

/** The read, with a 200 whose body is not what the page expects shown as an error, like any answer it cannot use. */
export function checkedRead<T>(read: ApiRead<unknown>, isExpected: Check<T>): ApiRead<T> {
  const { state } = read;
  if (state.kind !== 'ok') {
    return { ...read, state };
  }
  return { ...read, state: isExpected(state.body) ? { kind: 'ok', body: state.body } : { kind: 'error', status: 200 } };
}
