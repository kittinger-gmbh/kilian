import { useCallback, useEffect, useMemo, useState, type ReactNode } from "react";
import { ErrorFallback } from "../pages/ErrorFallback";
import { t } from "../i18n/de";
import { currentPath, isLocalPath, type AccountInfo, type AuthClient } from "./authClient";
import { AuthContext, type AuthContextValue } from "./authContext";

interface AuthGateProps {
  client: AuthClient;
  scopes: string[];
  children: ReactNode;
}

type GateState =
  | { status: "loading" }
  | { status: "ready"; account: AccountInfo }
  | { status: "expired" }
  | { status: "error" };

/**
 * Renders only "Wird geladen …" until sign-in is complete (FR-001), then the children.
 * Starts `loginRedirect` when there is no account and restores a local return path afterwards.
 */
export function AuthGate({ client, scopes, children }: AuthGateProps) {
  const [state, setState] = useState<GateState>({ status: "loading" });

  const signIn = useCallback(
    () => client.loginRedirect({ scopes, state: currentPath() }),
    [client, scopes],
  );

  useEffect(() => {
    let cancelled = false;

    async function start() {
      try {
        const result = await client.handleRedirectPromise();
        if (cancelled) {
          return;
        }
        const account = result?.account ?? client.getAllAccounts()[0];
        if (!account) {
          await signIn();
          return;
        }
        client.setActiveAccount(account);
        if (result) {
          const target = isLocalPath(result.state) ? result.state : "/start";
          window.history.replaceState(null, "", target);
        }
        setState({ status: "ready", account });
      } catch {
        if (!cancelled) {
          setState({ status: "error" });
        }
      }
    }

    void start();
    return () => {
      cancelled = true;
    };
  }, [client, signIn]);

  const onSessionExpired = useCallback(() => setState({ status: "expired" }), []);

  const value = useMemo<AuthContextValue | null>(
    () =>
      state.status === "ready"
        ? { client, account: state.account, scopes, onSessionExpired }
        : null,
    [client, scopes, state, onSessionExpired],
  );

  if (state.status === "error") {
    return (
      <ErrorFallback
        variant="signInFailed"
        onAction={() => {
          void signIn().catch(() => setState({ status: "error" }));
        }}
      />
    );
  }
  if (state.status === "expired") {
    return <p role="status">{t("session.expired")}</p>;
  }
  if (!value) {
    return <p role="status">{t("loading")}</p>;
  }
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
}
