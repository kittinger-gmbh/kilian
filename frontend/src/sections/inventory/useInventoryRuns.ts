import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { writeRun, useInventoryApi, type RunInput, type RunWriteResult } from "./runApi";
import type { InventoryRun } from "./types";

export type InventoryRunsState =
  | { status: "loading" }
  | { status: "ready"; runs: InventoryRun[] }
  | { status: "error"; network: boolean; traceId?: string };

/** A location as the run dialog offers it (`GET /api/stock-locations`). */
export interface LocationOption {
  id: string;
  name: string;
  isActive: boolean;
}

/** Reads the locations once, only when `enabled` (the run dialog needs them, Users never). */
export function useStockLocations(enabled: boolean): LocationOption[] {
  const api = useInventoryApi();
  const [locations, setLocations] = useState<LocationOption[]>([]);
  useEffect(() => {
    if (!enabled) return;
    let cancelled = false;
    api.getJson<LocationOption[]>("/api/stock-locations").then(
      (list) => {
        if (!cancelled) setLocations(list);
      },
      () => undefined,
    );
    return () => {
      cancelled = true;
    };
  }, [api, enabled]);
  return locations;
}

/** Reads the run list (`GET /api/inventory-runs`) and runs the list actions; the list is refreshed after close and reopen. */
export function useInventoryRuns() {
  const api = useInventoryApi();
  const [state, setState] = useState<InventoryRunsState>({ status: "loading" });
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);

  /** A failed refresh while a list is shown keeps that list. */
  const fetchList = useCallback(
    async (showLoading: boolean) => {
      if (showLoading) {
        setState({ status: "loading" });
      }
      try {
        const runs = await api.getJson<InventoryRun[]>("/api/inventory-runs");
        if (active.current) {
          setState({ status: "ready", runs });
        }
      } catch (error) {
        if (error instanceof SessionExpiredError || !active.current) {
          return;
        }
        setState((current) =>
          current.status === "ready" && !showLoading
            ? current
            : {
                status: "error",
                network: error instanceof NetworkError,
                traceId: error instanceof ApiError ? error.traceId : undefined,
              },
        );
      }
    },
    [api],
  );

  useEffect(() => {
    void fetchList(false);
  }, [fetchList]);

  const reload = useCallback(() => fetchList(true), [fetchList]);

  const create = useCallback(
    (input: RunInput): Promise<RunWriteResult> =>
      writeRun(api, "POST", "/api/inventory-runs", input),
    [api],
  );

  /** Close (`close`) or reopen (`reopen`) with the run's ETag; every outcome except "failed" refreshes the list. */
  const transition = useCallback(
    async (run: InventoryRun, action: "close" | "reopen"): Promise<RunWriteResult> => {
      const result = await writeRun(
        api,
        "POST",
        `/api/inventory-runs/${encodeURIComponent(run.id)}/${action}`,
        undefined,
        run.etag,
      );
      if (result.kind !== "failed") {
        await fetchList(false);
      }
      return result;
    },
    [api, fetchList],
  );

  const close = useCallback((run: InventoryRun) => transition(run, "close"), [transition]);
  const reopen = useCallback((run: InventoryRun) => transition(run, "reopen"), [transition]);

  return { state, reload, create, close, reopen };
}
