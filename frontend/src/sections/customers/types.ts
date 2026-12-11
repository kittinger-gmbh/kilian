import type { components } from "../../api/schema";

/** A customer in the list (`CustomerSummary`). */
export type CustomerSummary = components["schemas"]["CustomerSummary"];
/** A customer with revenue and stamps (`CustomerDetails`). */
export type CustomerDetails = components["schemas"]["CustomerDetails"];
/** One page of the list (`CustomerPage`). */
export type CustomerPage = components["schemas"]["CustomerPage"];
/** One page of a customer's sales and cancellations (`CustomerSalesPage`, newest first, 50 per page). */
export type CustomerSalesPage = components["schemas"]["CustomerSalesPage"];
/** A sale or cancellation of the customer (`CustomerSale`). */
export type CustomerSale = components["schemas"]["CustomerSale"];
/** A discount level as the level endpoint returns it. */
export type DiscountLevelResponse = components["schemas"]["DiscountLevelResponse"];
export type DuplicateMatch = components["schemas"]["DuplicateMatch"];
export type DuplicateResult = components["schemas"]["DuplicateResult"];
export type DuplicateQuery = components["schemas"]["DuplicateQuery"];
export type HistoryEntry = components["schemas"]["HistoryEntry"];
/** The body of `PUT /api/customers/{id}/active`. */
export type CustomerActiveInput = components["schemas"]["CustomerActiveInput"];
/** The body of `PUT /api/customers/{id}/card`; `null` generates the number. */
export type CustomerCardInput = components["schemas"]["CustomerCardInput"];

/**
 * The body of create and update. `discountLevelId` is read as given: absent on create means the default level,
 * `null` means none. The server derives that from the key, so `discountLevelGiven` is not sent.
 */
export type CustomerWrite = Omit<components["schemas"]["CustomerInput"], "discountLevelGiven">;

/** The columns the list sorts by (the server's `Sorts`). */
export const CUSTOMER_SORT_KEYS = [
  "name",
  "address",
  "email",
  "phone",
  "discountLevel",
  "cardNumber",
] as const;
export type CustomerSortKey = (typeof CUSTOMER_SORT_KEYS)[number];

/** A customer's status as the API names it. */
export type CustomerStatus = "active" | "deactivated" | "anonymised";

/** The list filters; an empty string means "not set". `discountLevel` is a level id, `none` or "". */
export interface CustomerFilters {
  name: string;
  address: string;
  email: string;
  phone: string;
  cardNumber: string;
  discountLevel: string;
}

/** One customer due for automatic anonymisation or deletion (`listCustomersDueForRetention`). */
export type RetentionDueItem = components["schemas"]["RetentionDueItem"];
