import type { AccountInfo } from "@azure/msal-browser";
import type { ReactNode } from "react";
import { vi } from "vitest";
import type { AuthClient } from "../../../src/auth/authClient";
import { AuthContext } from "../../../src/auth/authContext";

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;

const client = {
  acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
  logoutRedirect: vi.fn(),
} as unknown as AuthClient;

/** Provides the auth context that the print hook and the dialogs read the API client from. */
export function AuthWrapper({ children }: { children: ReactNode }) {
  return (
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      {children}
    </AuthContext.Provider>
  );
}
