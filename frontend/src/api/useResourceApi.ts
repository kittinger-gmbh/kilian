import { useCallback, useMemo } from "react";
import {
  ConflictError,
  NotFoundError,
  PreconditionFailedError,
  ValidationError,
  createApiClient,
} from "./client";
import { useAuth } from "../auth/authContext";
import type { HistoryEntry } from "../components/HistoryList";

/** Outcome of a status change, delete or edit on a details page. */
export type ResourceResult =
  | { kind: "saved"; data?: unknown }
  | { kind: "conflict" | "gone" | "failed" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "inUse"; count: number }
  /**
   * Refused because stock is left (409 `hasStock`): articles at a location (`count` is how many) or an article's total
   * (`stockTotal`, not 0).
   */
  | { kind: "hasStock"; count: number; stockTotal?: number }
  /** Refused because the item is one of the seeded fixed reasons (409 `fixedReason`). */
  | { kind: "fixedReason" }
  /** Refused because articles still reference the item (409 `hasArticles`); `count` is how many. */
  | { kind: "hasArticles"; count: number }
  /** Refused because finalized stock movements refer to the article (409 `hasStockMovements`); `count` is how many. */
  | { kind: "hasStockMovements"; count: number }
  /** Refused because inventory count entries refer to the article (409 `hasInventoryEntries`); `count` is how many. */
  | { kind: "hasInventoryEntries"; count: number }
  /** Refused because inventory runs refer to the location (409 `hasInventoryRuns`, any status); `count` is how many. */
  | { kind: "hasInventoryRuns"; count: number }
  /** Refused because active registers use the location (409 `usedByRegisters`); `names` are their names. */
  | { kind: "usedByRegisters"; names: string[] }
  | { kind: "blocked"; blockedBy: { type: string; id: string; label: string } };

/** Single-item reads and writes of one resource (`base` such as "/api/tax-rates") for details pages. */
export function useResourceApi(base: string) {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const path = useCallback((id: string) => `${base}/${encodeURIComponent(id)}`, [base]);

  const get = useCallback(<T>(id: string) => api.getJson<T>(path(id)), [api, path]);
  const history = useCallback(
    (id: string) => api.getJson<HistoryEntry[]>(`${path(id)}/history`),
    [api, path],
  );

  /** Maps 412/404/409 (and 400 field errors) to a result; anything else is "failed". */
  const run = useCallback(async (request: () => Promise<{ data?: unknown }>) => {
    try {
      const { data } = await request();
      return { kind: "saved", data } as ResourceResult;
    } catch (error) {
      if (error instanceof ValidationError) return { kind: "invalid", errors: error.errors };
      if (error instanceof PreconditionFailedError) return { kind: "conflict" };
      if (error instanceof NotFoundError) return { kind: "gone" };
      if (error instanceof ConflictError && error.code === "inUse") {
        return { kind: "inUse", count: error.count ?? 0 };
      }
      if (error instanceof ConflictError && error.code === "hasStock") {
        return { kind: "hasStock", count: error.count ?? 0, stockTotal: error.stockTotal };
      }
      if (error instanceof ConflictError && error.code === "fixedReason") {
        return { kind: "fixedReason" };
      }
      if (error instanceof ConflictError && error.code === "hasArticles") {
        return { kind: "hasArticles", count: error.count ?? 0 };
      }
      if (error instanceof ConflictError && error.code === "hasStockMovements") {
        return { kind: "hasStockMovements", count: error.count ?? 0 };
      }
      if (error instanceof ConflictError && error.code === "hasInventoryEntries") {
        return { kind: "hasInventoryEntries", count: error.count ?? 0 };
      }
      if (error instanceof ConflictError && error.code === "hasInventoryRuns") {
        return { kind: "hasInventoryRuns", count: error.count ?? 0 };
      }
      if (error instanceof ConflictError && error.code === "usedByRegisters") {
        return { kind: "usedByRegisters", names: error.names ?? [] };
      }
      if (
        error instanceof ConflictError &&
        error.code === "reactivationBlocked" &&
        error.blockedBy
      ) {
        return { kind: "blocked", blockedBy: error.blockedBy };
      }
      return { kind: "failed" };
    }
  }, []) as (request: () => Promise<{ data?: unknown }>) => Promise<ResourceResult>;

  const update = useCallback(
    (id: string, body: unknown, etag: string) =>
      run(() => api.send("PUT", path(id), { body, etag })),
    [api, path, run],
  );
  const setActive = useCallback(
    (id: string, isActive: boolean, etag: string) =>
      run(() => api.send("PUT", `${path(id)}/active`, { body: { isActive }, etag })),
    [api, path, run],
  );
  const remove = useCallback(
    (id: string, etag: string) => run(() => api.send("DELETE", path(id), { etag })),
    [api, path, run],
  );

  return { api, get, history, update, setActive, remove };
}
