import { useCallback, useEffect, useMemo, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import type { MovementType, StockMovementList } from "./types";

/** The filters of the list, as they live in the address (`/start/lagerbewegungen?status=…`). */
export interface MovementCriteria {
  status: "all" | "open" | "finalized";
  type?: MovementType;
  reasonId?: string;
  locationId?: string;
  vendorId?: string;
  page: number;
}

export type ListLoad =
  | { status: "loading" }
  | { status: "ready"; data: StockMovementList }
  | { status: "error"; network: boolean; traceId?: string };

const TYPES: readonly MovementType[] = ["delivery", "transfer", "correction"];
const STATUSES = ["all", "open", "finalized"] as const;
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** The typed criteria of an address; unknown or malformed values fall back to "no filter" (the server answers the same). */
export function criteriaOf(params: URLSearchParams): MovementCriteria {
  const status = params.get("status");
  const type = params.get("type");
  const id = (key: string) => {
    const value = params.get(key);
    return value && UUID.test(value) ? value : undefined;
  };
  const page = Number(params.get("page"));
  return {
    status: STATUSES.find((s) => s === status) ?? "all",
    type: TYPES.find((s) => s === type),
    reasonId: id("reasonId"),
    locationId: id("locationId"),
    vendorId: id("vendorId"),
    page: Number.isInteger(page) && page >= 1 ? page : 1,
  };
}

/** The query string sent to the list: only the set criteria, in a fixed order. */
export function queryOf(criteria: MovementCriteria): string {
  const query = new URLSearchParams();
  if (criteria.status !== "all") query.set("status", criteria.status);
  if (criteria.type) query.set("type", criteria.type);
  if (criteria.reasonId) query.set("reasonId", criteria.reasonId);
  if (criteria.locationId) query.set("locationId", criteria.locationId);
  if (criteria.vendorId) query.set("vendorId", criteria.vendorId);
  if (criteria.page > 1) query.set("page", String(criteria.page));
  return query.toString();
}

export const hasFilters = (criteria: MovementCriteria) =>
  criteria.status !== "all" ||
  Boolean(criteria.type || criteria.reasonId || criteria.locationId || criteria.vendorId);

export function filterCountOf(criteria: MovementCriteria): number {
  return [
    criteria.status !== "all",
    criteria.type,
    criteria.reasonId,
    criteria.locationId,
    criteria.vendorId,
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
    (change: Partial<Record<keyof MovementCriteria, string | undefined>>) => {
      setParams(
        (current) => {
          const next = new URLSearchParams(current);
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
