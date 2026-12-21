/** One customer, as `GET /t/{key}/customers` answers it, ordered by code. */
export interface CustomerItem {
  /** The customer's id, a GUID. */
  id: string;
  code: string;
  name: string;
}
