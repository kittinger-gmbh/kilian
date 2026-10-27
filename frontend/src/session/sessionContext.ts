import { createContext, useContext, useMemo } from "react";
import type { components } from "../api/schema";
import { hasPermission, type Permission } from "./hasPermission";

/** Response of `GET /api/me`, generated from the backend OpenAPI document. */
export type CurrentUser = components["schemas"]["CurrentUser"];

/** What `SessionProvider` stores in the context. */
export interface SessionState {
  user: CurrentUser;
  reload: () => Promise<void>;
}

/** What `useSession` returns: the state plus the permission check for the current user. */
export interface SessionValue extends SessionState {
  hasPermission: (permission: Permission) => boolean;
}

export const SessionContext = createContext<SessionState | null>(null);

export function useSession(): SessionValue {
  const state = useContext(SessionContext);
  if (!state) {
    throw new Error("useSession must be used inside SessionProvider");
  }
  const { user, reload } = state;
  return useMemo(
    () => ({
      user,
      reload,
      hasPermission: (permission: Permission) => hasPermission(user, permission),
    }),
    [user, reload],
  );
}
