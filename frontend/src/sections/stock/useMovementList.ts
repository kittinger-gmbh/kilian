import { useCallback, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import type { ListedMovementType, StockMovementList } from "./types";

/** The filters of the list, as they live in the address (`/start/lagerbewegungen?type=…`). */
export interface MovementCriteria {
  type?: ListedMovementType;
  reasonId?: string;
  /** Von: a location (transfer source, correction decrease) or a vendor (delivery); at most one of the two. */
  fromLocationId?: string;
  fromVendorId?: string;
  /** Nach: a location. */
  toLocationId?: string;
  page: number;
}

/** The parameters of the address that `apply` sets: `from` is `location:<id>` or `vendor:<id>`, `to` is a location id. */
export type MovementChange = Partial<
  Record<"type" | "reasonId" | "from" | "to" | "page", string | undefined>
>;

/** The value of the Von select for the criteria: `location:<id>`, `vendor:<id>` or `all`. */
export const fromValueOf = (criteria: MovementCriteria) =>
  criteria.fromLocationId
    ? `location:${criteria.fromLocationId}`
    : criteria.fromVendorId
      ? `vendor:${criteria.fromVendorId}`
      : "all";

export type ListLoad =
  | { status: "loading" }
  | { status: "ready"; data: StockMovementList }
  | { status: "error"; network: boolean; traceId?: string };

const TYPES: readonly ListedMovementType[] = ["delivery", "transfer", "correction", "sale"];
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The typed criteria of an address; unknown or malformed values fall back to "no filter" (the server answers the same). */
export function criteriaOf(params: URLSearchParams): MovementCriteria {
  const type = params.get("type");
  const id = (key: string) => {
    const value = params.get(key);
    return value && UUID.test(value) ? value : undefined;
  };
  const page = Number(params.get("page"));
  const from = /^(location|vendor):(.+)$/.exec(params.get("from") ?? "");
  const fromId = from?.[2] && UUID.test(from[2]) ? from[2] : undefined;
  return {
    type: TYPES.find((s) => s === type),
    reasonId: id("reasonId"),
    fromLocationId: from?.[1] === "location" ? fromId : undefined,
    fromVendorId: from?.[1] === "vendor" ? fromId : undefined,
    toLocationId: id("to"),
    page: Number.isInteger(page) && page >= 1 ? page : 1,
  };
}

/** The query string sent to the list: only the set criteria, in a fixed order. */
export function queryOf(criteria: MovementCriteria): string {
  const query = new URLSearchParams();
  if (criteria.type) query.set("type", criteria.type);
  if (criteria.reasonId) query.set("reasonId", criteria.reasonId);
  if (criteria.fromLocationId) query.set("fromLocationId", criteria.fromLocationId);
  if (criteria.fromVendorId) query.set("fromVendorId", criteria.fromVendorId);
  if (criteria.toLocationId) query.set("toLocationId", criteria.toLocationId);
  if (criteria.page > 1) query.set("page", String(criteria.page));
  return query.toString();
}

export const hasFilters = (criteria: MovementCriteria) =>
  Boolean(
    criteria.type ||
    criteria.reasonId ||
    criteria.fromLocationId ||
    criteria.fromVendorId ||
    criteria.toLocationId,
  );

export function filterCountOf(criteria: MovementCriteria): number {
  return [
    criteria.type,
    criteria.reasonId,
    criteria.fromLocationId ?? criteria.fromVendorId,
    criteria.toLocationId,
  ].filter(Boolean).length;
}

/**
 * The movement list for the criteria in the address: reads it on every change and keeps the filters in the address, so a
 * reload or a back step shows the same list. Changing a filter starts again at page 1.
 */
export function useMovementList() {
  const [params, setParams] = useSearchParams();
  const { api } = useResourceApi("/api/stock-movements");
  const criteria = useMemo(() => criteriaOf(params), [params]);
  const query = useMemo(() => queryOf(criteria), [criteria]);
  const [attempt, setAttempt] = useState(0);
  // The answer belongs to the address and attempt it was read for; until then the list is loading.
  const [answer, setAnswer] = useState<{ key: string; load: ListLoad } | null>(null);
  const key = `${query}#${attempt}`;
  const load: ListLoad = answer?.key === key ? answer.load : { status: "loading" };

  useEffect(() => {
    let cancelled = false;
    api.getJson<StockMovementList>(`/api/stock-movements${query ? `?${query}` : ""}`).then(
      (data) => {
        if (!cancelled) setAnswer({ key, load: { status: "ready", data } });
      },
      (error: unknown) => {
        if (cancelled || error instanceof SessionExpiredError) return;
        setAnswer({
          key,
          load: {
            status: "error",
            network: error instanceof NetworkError,
            traceId: error instanceof ApiError ? error.traceId : undefined,
          },
        });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api, query, key]);

  /** Sets (or with `undefined` removes) the given criteria; any change except the page starts again at page 1. */
  const apply = useCallback(
    (change: MovementChange) => {
      setParams(
        (current) => {
          const next = new URLSearchParams(current);
          // The status filter is gone; an old address drops it with the first change.
          next.delete("status");
          for (const [key, value] of Object.entries(change)) {
            if (value === undefined || value === "" || value === "all") next.delete(key);
            else next.set(key, value);
          }
          if (!("page" in change)) next.delete("page");
          return next;
        },
        { replace: false },
      );
    },
    [setParams],
  );

  const setPage = useCallback((page: number) => apply({ page: String(page) }), [apply]);
  const reset = useCallback(
    () => setParams(new URLSearchParams(), { replace: false }),
    [setParams],
  );
  const retry = useCallback(() => setAttempt((n) => n + 1), []);

  return { criteria, load, apply, setPage, reset, retry };
}
