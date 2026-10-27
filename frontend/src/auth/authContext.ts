import { createContext, useContext } from "react";
import type { AccountInfo, AuthClient } from "./authClient";

export interface AuthContextValue {
  client: AuthClient;
  account: AccountInfo;
  scopes: string[];
  /** Shows `session.expired`, then starts a new sign-in (used by the API client). */
  onSessionExpired: () => void;
}

export const AuthContext = createContext<AuthContextValue | null>(null);

export function useAuth(): AuthContextValue {
  const value = useContext(AuthContext);
  if (!value) {
    throw new Error("useAuth must be used inside AuthGate");
  }
  return value;
}
