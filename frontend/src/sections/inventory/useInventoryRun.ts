import { useCallback, useEffect, useState } from "react";
import { ApiError, NetworkError, NotFoundError, SessionExpiredError } from "../../api/client";
import { useInventoryApi } from "./runApi";
import type { InventoryRunDetails } from "./types";

export type InventoryRunLoad =
  | { status: "loading" }
  | { status: "ready"; run: InventoryRunDetails }
  | { status: "gone" }
  | { status: "error"; network: boolean; traceId?: string };

/**
 * Loads one run with its ETag and stamps (`GET /api/inventory-runs/{id}`) for the run pages. `reload` reads it again
 * (after a 412), `replace` takes a run the server answered with (a save, close or reopen).
 */
export function useInventoryRun(id: string) {
  const api = useInventoryApi();
  const [state, setState] = useState<InventoryRunLoad>({ status: "loading" });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let cancelled = false;
    api.getJson<InventoryRunDetails>(`/api/inventory-runs/${encodeURIComponent(id)}`).then(
      (run) => {
        if (!cancelled) setState({ status: "ready", run });
      },
      (error: unknown) => {
        if (cancelled || error instanceof SessionExpiredError) return;
        setState(
          error instanceof NotFoundError
            ? { status: "gone" }
            : {
                status: "error",
                network: error instanceof NetworkError,
                traceId: error instanceof ApiError ? error.traceId : undefined,
              },
        );
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api, id, attempt]);

  const reload = useCallback(() => setAttempt((n) => n + 1), []);
  const replace = useCallback((run: InventoryRunDetails) => setState({ status: "ready", run }), []);

  // Another run (another address) shows the loading state until its own copy arrives.
  const shown: InventoryRunLoad =
    state.status === "ready" && state.run.id !== id ? { status: "loading" } : state;
  return { state: shown, reload, replace };
}
