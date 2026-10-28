import { useEffect, useRef, useState } from "react";
import { ApiError, NetworkError, NotFoundError, SessionExpiredError } from "../api/client";

export type DetailsState<T> =
  | { status: "loading" }
  | { status: "ready"; details: T }
  | { status: "gone" }
  | { status: "error"; network: boolean; traceId?: string };

/**
 * Loads one item for a details page. `refresh` reads it again without showing the loading state
 * (after a save); `retry` starts from the loading state. `load` must be stable.
 */
export function useDetails<T>(load: (id: string) => Promise<T>, id: string) {
  const [state, setState] = useState<DetailsState<T>>({ status: "loading" });
  const [version, setVersion] = useState(0);
  const [attempt, setAttempt] = useState(0);
  const loadedFor = useRef<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    if (loadedFor.current !== id) {
      setState({ status: "loading" });
    }
    load(id).then(
      (details) => {
        if (cancelled) return;
        loadedFor.current = id;
        setState({ status: "ready", details });
      },
      (error: unknown) => {
        if (cancelled || error instanceof SessionExpiredError) return;
        loadedFor.current = null;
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
  }, [load, id, version, attempt]);

  return {
    state,
    version,
    refresh: () => setVersion((v) => v + 1),
    retry: () => setAttempt((n) => n + 1),
  };
}
