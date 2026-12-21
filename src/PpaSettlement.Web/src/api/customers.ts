import { isListOf, isObject, isText } from './shape';

/** One customer, as `GET /t/{key}/customers` answers it, ordered by code. */
export interface CustomerItem {
  /** The customer's id, a GUID. */
  id: string;
  code: string;
  name: string;
}

/** Whether a body is the customers' list. */
export const isCustomerList = isListOf(isObject<CustomerItem>({ id: isText, code: isText, name: isText }));
