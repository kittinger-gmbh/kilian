import { useCallback, useEffect, useMemo, useState, type ReactNode } from "react";
import { ApiError, NetworkError, SessionExpiredError, createApiClient } from "../api/client";
import { useAuth } from "../auth/authContext";
import { t } from "../i18n/de";
import { ErrorFallback } from "../pages/ErrorFallback";
import { SessionContext, type CurrentUser, type SessionState } from "./sessionContext";

/** Reload /api/me when the window regains focus after this long (research R3). */
const REFRESH_AFTER_MS = 15 * 60 * 1000;

type LoadState =
  | { status: "loading" }
  | { status: "ready"; user: CurrentUser; loadedAt: number }
  | { status: "error"; network: boolean; traceId?: string };

export function SessionProvider({ children }: { children: ReactNode }) {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<LoadState>({ status: "loading" });

  /** Fetches the current user; resolves to null when the session expired (the auth layer takes over). */
  const fetchState = useCallback(async (): Promise<LoadState | null> => {
    try {
      const user = await api.getJson<CurrentUser>("/api/me");
      return { status: "ready", user, loadedAt: Date.now() };
    } catch (error) {
      if (error instanceof SessionExpiredError) {
        return null;
      }
      return {
        status: "error",
        network: error instanceof NetworkError,
        traceId: error instanceof ApiError ? error.traceId : undefined,
      };
    }
  }, [api]);

  const load = useCallback(async () => {
    const next = await fetchState();
    if (next) {
      setState(next);
    }
  }, [fetchState]);

  useEffect(() => {
    let active = true;
    void fetchState().then((next) => {
      if (active && next) {
        setState(next);
      }
    });
    return () => {
      active = false;
    };
  }, [fetchState]);

  const loadedAt = state.status === "ready" ? state.loadedAt : 0;
  useEffect(() => {
    function onFocus() {
      if (loadedAt > 0 && Date.now() - loadedAt > REFRESH_AFTER_MS) {
        void load();
      }
    }
    window.addEventListener("focus", onFocus);
    return () => window.removeEventListener("focus", onFocus);
  }, [load, loadedAt]);

  const value = useMemo<SessionState | null>(
    () => (state.status === "ready" ? { user: state.user, reload: load } : null),
    [state, load],
  );

  if (state.status === "error") {
    return (
      <ErrorFallback
        variant={state.network ? "network" : "unexpected"}
        traceId={state.traceId}
        onAction={() => {
          setState({ status: "loading" });
          void load();
        }}
      />
    );
  }
  if (!value) {
    return <p role="status">{t("loading")}</p>;
  }
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}
