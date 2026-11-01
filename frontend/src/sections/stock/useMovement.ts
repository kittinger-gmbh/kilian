import { useCallback, useEffect, useRef, useState } from "react";
import { useLocation } from "react-router";
import {
  ApiError,
  NetworkError,
  NotFoundError,
  SessionExpiredError,
  type ApiClient,
} from "../../api/client";
import type { StockMovement } from "./types";

export type MovementLoad =
  /** `/start/lieferung` and the other entry routes: nothing is stored yet. */
  | { status: "new" }
  | { status: "loading" }
  | { status: "ready"; movement: StockMovement }
  | { status: "gone" }
  | { status: "error"; network: boolean; traceId?: string };

export interface UseMovement {
  state: MovementLoad;
  /** Changes whenever the editor has to start over from `state` (a load, a reload, a new entry route). Use it as the editor's `key`. */
  key: number;
  /** The editor created the draft: the route changes to its address and the movement must not be loaded again. */
  markCreated: (id: string) => void;
  /** Takes a movement the server answered with (finalize, a 412 body) as the new stored state; the editor restarts from it. */
  replace: (movement: StockMovement) => void;
  /** Reads the movement again (the editor restarts from it). */
  reload: () => void;
}

/**
 * Loads the movement of `/start/lagerbewegungen/:id`, or reports `new` on the entry routes. The editor holds the state that is
 * being edited; this hook holds the stored copy it started from. A draft that the editor created itself is never read back:
 * the route changes to its address while the editor stays mounted and keeps what is on screen (research R4).
 */
export function useMovement(api: ApiClient, routeId: string | undefined): UseMovement {
  const [state, setState] = useState<MovementLoad>(
    routeId === undefined ? { status: "new" } : { status: "loading" },
  );
  const [key, setKey] = useState(0);
  const [attempt, setAttempt] = useState(0);
  const created = useRef<string | null>(null);
  const lastRoute = useRef<string | undefined>(routeId);
  const loadedAttempt = useRef(attempt);
  // The entry routes (`/start/lieferung`, `/start/umlagern`, ...) share this component: their path tells them apart.
  const { pathname } = useLocation();
  const entry = routeId === undefined ? pathname : undefined;
  const lastEntry = useRef(entry);

  useEffect(() => {
    const previous = lastRoute.current;
    lastRoute.current = routeId;
    const switchedEntry = entry !== undefined && entry !== lastEntry.current;
    lastEntry.current = entry;
    const reloading = loadedAttempt.current !== attempt;
    loadedAttempt.current = attempt;

    if (routeId === undefined) {
      if (previous !== undefined || switchedEntry) {
        // From a draft or another entry route (sidebar): a fresh, empty editor.
        created.current = null;
        setState({ status: "new" });
        setKey((k) => k + 1);
      }
      return;
    }
    if (routeId === created.current && !reloading) return;

    let cancelled = false;
    setState({ status: "loading" });
    api.getJson<StockMovement>(`/api/stock-movements/${encodeURIComponent(routeId)}`).then(
      (movement) => {
        if (cancelled) return;
        setState({ status: "ready", movement });
        setKey((k) => k + 1);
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
  }, [api, routeId, attempt, entry]);

  const markCreated = useCallback((id: string) => {
    created.current = id;
  }, []);

  const replace = useCallback((movement: StockMovement) => {
    created.current = movement.id;
    setState({ status: "ready", movement });
    setKey((k) => k + 1);
  }, []);

  const reload = useCallback(() => setAttempt((n) => n + 1), []);

  return { state, key, markCreated, replace, reload };
}
