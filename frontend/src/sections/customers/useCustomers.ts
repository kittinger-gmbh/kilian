import { useCallback, useEffect, useMemo, useState } from "react";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  SessionExpiredError,
  ValidationError,
  createApiClient,
} from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type { HistoryEntry } from "../../components/HistoryList";
import type {
  CustomerDetails,
  CustomerActiveInput,
  CustomerCardInput,
  CustomerFilters,
  CustomerPage,
  CustomerSalesPage,
  CustomerSummary,
  CustomerSortKey,
  CustomerWrite,
  DiscountLevelResponse,
  DuplicateQuery,
  DuplicateResult,
  RetentionDueItem,
} from "./types";

/** The list criteria as the query body takes them: empty filters are left out. */
export interface QueryCriteria {
  filters: CustomerFilters;
  includeInactive: boolean;
  sort: CustomerSortKey | null;
  direction: "asc" | "desc";
}

/** The body of `POST /api/customers/query`. */
export function queryBody(criteria: QueryCriteria, page: number): Record<string, unknown> {
  const body: Record<string, unknown> = { includeInactive: criteria.includeInactive, page };
  for (const [key, value] of Object.entries(criteria.filters)) {
    if (value !== "") body[key] = value;
  }
  if (criteria.sort !== null) {
    body.sort = criteria.sort;
    body.direction = criteria.direction;
  }
  return body;
}

/** One page of the list with its counts as numbers (the schema types them as number or string). */
export interface CustomerListPageData {
  items: CustomerSummary[];
  page: number;
  pageSize: number;
  /** Matching the criteria. */
  total: number;
  /** In the shown status set, whatever the criteria. */
  totalAll: number;
}

/** A customer with the ETag that the next write sends as `If-Match`. */
export interface CustomerRead {
  customer: CustomerDetails;
  etag: string;
}

/** The outcome of a save: `invalid` carries the field errors, `conflict` is 412, `inactive` a 409 `customerInactive`. */
export type CustomerSaveResult =
  | { kind: "saved"; customer: CustomerDetails }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "cardNumberTaken" }
  | { kind: "conflict" }
  | { kind: "inactive" }
  | { kind: "gone" }
  | { kind: "failed" };

/** The customer API of the customer pages; each call maps the refusals the pages show. */
export function useCustomerApi() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );

  const query = useCallback(
    async (
      criteria: QueryCriteria,
      page: number,
      signal?: AbortSignal,
    ): Promise<CustomerListPageData> => {
      const { data } = await api.send<CustomerPage>("POST", "/api/customers/query", {
        body: queryBody(criteria, page),
        signal,
      });
      const result = data as CustomerPage;
      return {
        items: result.items,
        page: Number(result.page),
        pageSize: Number(result.pageSize),
        total: Number(result.total),
        totalAll: Number(result.totalAll),
      } satisfies CustomerListPageData;
    },
    [api],
  );

  const read = useCallback(
    async (id: string): Promise<CustomerRead> => {
      const { data, etag } = await api.send<CustomerDetails>(
        "GET",
        `/api/customers/${encodeURIComponent(id)}`,
      );
      const customer = data as CustomerDetails;
      return { customer, etag: etag ?? "" };
    },
    [api],
  );

  const create = useCallback(
    (input: CustomerWrite) =>
      save(() => api.send<CustomerDetails>("POST", "/api/customers", { body: input })),
    [api],
  );

  const update = useCallback(
    (id: string, input: CustomerWrite, etag: string) =>
      save(() =>
        api.send<CustomerDetails>("PUT", `/api/customers/${encodeURIComponent(id)}`, {
          body: input,
          etag,
        }),
      ),
    [api],
  );

  const duplicates = useCallback(
    (body: DuplicateQuery) =>
      api
        .send<DuplicateResult>("POST", "/api/customers/duplicates", { body })
        .then((response) => response.data as DuplicateResult),
    [api],
  );

  const history = useCallback(
    (id: string) => api.getJson<HistoryEntry[]>(`/api/customers/${encodeURIComponent(id)}/history`),
    [api],
  );

  /** One page of the customer's sales (`page` is the only query value; personal data stays out of the URL). */
  const sales = useCallback(
    (id: string, page: number) =>
      api.getJson<CustomerSalesPage>(`/api/customers/${encodeURIComponent(id)}/sales?page=${page}`),
    [api],
  );

  /** Deactivate (`active` false) or reactivate, with the ETag of the read (`If-Match`). */
  const setActive = useCallback(
    (id: string, active: boolean, etag: string) =>
      act(() =>
        api.send<CustomerDetails>("PUT", `${customerPath(id)}/active`, {
          body: { active } satisfies CustomerActiveInput,
          etag,
        }),
      ),
    [api],
  );

  const remove = useCallback(
    (id: string, etag: string) => act(() => api.send("DELETE", customerPath(id), { etag })),
    [api],
  );

  const anonymise = useCallback(
    (id: string, etag: string) =>
      act(() => api.send<CustomerDetails>("POST", `${customerPath(id)}/anonymise`, { etag })),
    [api],
  );

  /** `cardNumber` null: the number is generated. */
  const replaceCard = useCallback(
    (id: string, cardNumber: string | null, etag: string) =>
      act(() =>
        api.send<CustomerDetails>("PUT", `${customerPath(id)}/card`, {
          body: { cardNumber } satisfies CustomerCardInput,
          etag,
        }),
      ),
    [api],
  );

  /** Customers due for retention within 30 days (`customers.manage`), by due date. */
  const dueForRetention = useCallback(
    () => api.getJson<RetentionDueItem[]>("/api/customers/retention-due"),
    [api],
  );

  return {
    api,
    query,
    read,
    create,
    update,
    duplicates,
    history,
    sales,
    setActive,
    remove,
    anonymise,
    replaceCard,
    dueForRetention,
  };
}

/** Runs a write and maps its refusals; a 409 `cardNumberTaken` and a 400 field error stay with their field. */
async function save(request: () => Promise<{ data?: unknown }>): Promise<CustomerSaveResult> {
  try {
    const { data } = await request();
    return { kind: "saved", customer: data as CustomerDetails };
  } catch (error) {
    if (error instanceof ValidationError) return { kind: "invalid", errors: error.errors };
    if (error instanceof PreconditionFailedError) return { kind: "conflict" };
    if (error instanceof NotFoundError) return { kind: "gone" };
    if (error instanceof ConflictError && error.code === "cardNumberTaken") {
      return { kind: "cardNumberTaken" };
    }
    if (error instanceof ConflictError && error.code === "customerInactive") {
      return { kind: "inactive" };
    }
    return { kind: "failed" };
  }
}

/**
 * The outcome of one action on a customer (activate, delete, anonymise, replace the card). `done` carries the
 * customer as the server returns it (none after a delete) and its new ETag; `cardNumberTaken` keeps the card dialog
 * open; `conflict` is 412; `refused` is any other 409 (inactive, anonymised, has sales); `failed` is the rest.
 */
export type CustomerActionResult =
  | { kind: "done"; customer: CustomerDetails | null; etag: string }
  | { kind: "cardNumberTaken" }
  /** A 400 for the supplied card number (the server checks it); the dialog keeps open. */
  | { kind: "invalid" }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "refused" }
  | { kind: "failed" };

function customerPath(id: string): string {
  return `/api/customers/${encodeURIComponent(id)}`;
}

/** Runs one action request and maps its refusals (see `CustomerActionResult`). */
async function act(
  request: () => Promise<{ data?: unknown; etag?: string | null }>,
): Promise<CustomerActionResult> {
  try {
    const { data, etag } = await request();
    return { kind: "done", customer: (data ?? null) as CustomerDetails | null, etag: etag ?? "" };
  } catch (error) {
    if (error instanceof ValidationError) return { kind: "invalid" };
    if (error instanceof PreconditionFailedError) return { kind: "conflict" };
    if (error instanceof NotFoundError) return { kind: "gone" };
    if (error instanceof ConflictError && error.code === "cardNumberTaken") {
      return { kind: "cardNumberTaken" };
    }
    if (error instanceof ConflictError) return { kind: "refused" };
    return { kind: "failed" };
  }
}

/** The discount levels for the pickers: all of them, the default one first on the form. */
export type LevelsState =
  | { status: "loading" }
  | { status: "ready"; levels: DiscountLevelResponse[] }
  | { status: "error" };

export function useDiscountLevelOptions(): LevelsState {
  const { api } = useCustomerApi();
  const [state, setState] = useState<LevelsState>({ status: "loading" });

  useEffect(() => {
    let cancelled = false;
    api.getJson<DiscountLevelResponse[]>("/api/discount-levels").then(
      (levels) => {
        if (!cancelled) setState({ status: "ready", levels });
      },
      (error: unknown) => {
        if (!cancelled && !(error instanceof SessionExpiredError)) setState({ status: "error" });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api]);

  return state;
}
