import type { AccountInfo } from "@azure/msal-browser";
import type { ReactNode } from "react";
import { vi } from "vitest";
import type { AuthClient } from "../../../src/auth/authClient";
import { MemoryRouter } from "react-router";
import { AuthContext } from "../../../src/auth/authContext";

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;

const client = {
  acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
  logoutRedirect: vi.fn(),
} as unknown as AuthClient;

/**
 * Provides the auth context that the print hook and the dialogs read the API client from, and a router (the printer
 * links of the dialogs need one).
 */
export function AuthWrapper({ children }: { children: ReactNode }) {
  return (
    <MemoryRouter>
      <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
        {children}
      </AuthContext.Provider>
    </MemoryRouter>
  );
}

/** A printer as `GET /api/printers` lists it (feature 011). */
export const printer = (over: Record<string, unknown> = {}) => ({
  id: "0195f6a0-0000-7000-8000-0000000000a1",
  name: "Kasse",
  model: "LW450",
  type: "label",
  isDefault: true,
  status: "ready",
  statusMessage: null,
  statusReportedAt: null,
  available: true,
  certificateNotAfter: null,
  ...over,
});

export const KASSE = printer();
export const KELLER = printer({
  id: "0195f6a0-0000-7000-8000-0000000000a2",
  name: "Keller",
  isDefault: false,
  status: "switchedOff",
  available: false,
});
export const LAGER = printer({
  id: "0195f6a0-0000-7000-8000-0000000000a3",
  name: "Lager",
  isDefault: false,
});
