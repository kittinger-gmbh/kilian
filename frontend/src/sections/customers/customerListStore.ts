import { useSyncExternalStore } from "react";
import type { CustomerFilters, CustomerSortKey } from "./types";

/**
 * The state of the customer list: filters, the switch and the sort. It lives in memory only (FR-003): it is kept
 * when the person leaves for a customer's details and comes back, and it is never written to the address,
 * `localStorage` or `sessionStorage`. Only `page` is in the address.
 */
export interface CustomerListState {
  filters: CustomerFilters;
  includeInactive: boolean;
  /** The sorted column; `null` means no sort (the server then sorts by name). */
  sort: CustomerSortKey | null;
  direction: "asc" | "desc";
}

export type CustomerFilterKey = keyof CustomerFilters;

const NO_FILTERS: CustomerFilters = {
  name: "",
  address: "",
  email: "",
  phone: "",
  cardNumber: "",
  discountLevel: "",
};

const DEFAULT_STATE: CustomerListState = {
  filters: NO_FILTERS,
  includeInactive: false,
  sort: "name",
  direction: "asc",
};

let state: CustomerListState = DEFAULT_STATE;
const listeners = new Set<() => void>();

function update(next: CustomerListState): void {
  state = next;
  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

const actions = {
  setFilter(key: CustomerFilterKey, value: string): void {
    update({ ...state, filters: { ...state.filters, [key]: value } });
  },
  setIncludeInactive(includeInactive: boolean): void {
    update({ ...state, includeInactive });
  },
  setSort(sort: CustomerSortKey | null, direction: "asc" | "desc"): void {
    update({ ...state, sort, direction });
  },
  reset(): void {
    update(DEFAULT_STATE);
  },
};

/** The list state and its actions; every reader sees the same in-memory state. */
export function useCustomerListStore() {
  const current = useSyncExternalStore(subscribe, () => state);
  return { ...current, ...actions };
}
