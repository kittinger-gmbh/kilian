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

/**
 * Outcome of a status change, delete or edit on a details page. A 409 whose code the caller listed as a refusal
 * arrives as `refused`: `code` names the refusal, the rest is the detail of the response (`count` is how many items
 * stand in the way, `names` their names, `stockTotal` an article's total stock, `blockedBy` the item that blocks).
 */
export type ResourceResult =
  | { kind: "saved"; data?: unknown }
  | { kind: "conflict" | "gone" | "failed" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | {
      kind: "refused";
      code: string;
      count: number;
      names: string[];
      stockTotal?: number;
      blockedBy?: { type: string; id: string; label: string };
    };

/** A refused result narrowed from `ResourceResult`. */
export type Refused = Extract<ResourceResult, { kind: "refused" }>;

/** In `refusals`: every 409 with a code is a refusal. */
export const ANY_CODE = "*";

const NO_REFUSALS: readonly string[] = [];

/**
 * Single-item reads and writes of one resource (`base` such as "/api/tax-rates") for details pages. `refusals` lists
 * the 409 codes the caller shows its own text for (a stable list, e.g. a module constant); other 409s are "failed".
 */
export function useResourceApi(base: string, refusals: readonly string[] = NO_REFUSALS) {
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
  const run = useCallback(
    async (request: () => Promise<{ data?: unknown }>) => {
      try {
        const { data } = await request();
        return { kind: "saved", data } as ResourceResult;
      } catch (error) {
        if (error instanceof ValidationError) return { kind: "invalid", errors: error.errors };
        if (error instanceof PreconditionFailedError) return { kind: "conflict" };
        if (error instanceof NotFoundError) return { kind: "gone" };
        if (
          error instanceof ConflictError &&
          error.code &&
          (refusals.includes(error.code) || refusals.includes(ANY_CODE))
        ) {
          return {
            kind: "refused",
            code: error.code,
            count: error.count ?? 0,
            names: error.names ?? [],
            stockTotal: error.stockTotal,
            blockedBy: error.blockedBy,
          };
        }
        return { kind: "failed" };
      }
    },
    [refusals],
  ) as (request: () => Promise<{ data?: unknown }>) => Promise<ResourceResult>;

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
