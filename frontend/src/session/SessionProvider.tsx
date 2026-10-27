import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { ApiError, NetworkError, SessionExpiredError, createApiClient } from "../api/client";
import { useAuth } from "../auth/authContext";
import { t } from "../i18n/de";
import { ErrorFallback } from "../pages/ErrorFallback";
import { SessionContext, type CurrentUser, type SessionState } from "./sessionContext";

/** Reload /api/me when the window regains focus after this long (research R3). */
const REFRESH_AFTER_MS = 15 * 60 * 1000;

type LoadState =
  | { status: "loading" }
  | { status: "ready"; user: CurrentUser }
  | { status: "error"; network: boolean; traceId?: string };

export function SessionProvider({ children }: { children: ReactNode }) {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<LoadState>({ status: "loading" });
  const loadedAt = useRef(0);

  const load = useCallback(async () => {
    try {
      const user = await api.getJson<CurrentUser>("/api/me");
      loadedAt.current = Date.now();
      setState({ status: "ready", user });
    } catch (error) {
      if (error instanceof SessionExpiredError) {
        return;
      }
      setState({
        status: "error",
        network: error instanceof NetworkError,
        traceId: error instanceof ApiError ? error.traceId : undefined,
      });
    }
  }, [api]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    function onFocus() {
      if (loadedAt.current > 0 && Date.now() - loadedAt.current > REFRESH_AFTER_MS) {
        void load();
      }
    }
    window.addEventListener("focus", onFocus);
    return () => window.removeEventListener("focus", onFocus);
  }, [load]);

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
