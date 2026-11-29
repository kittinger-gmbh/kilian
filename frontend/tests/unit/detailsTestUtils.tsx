import { render } from "@testing-library/react";
import type { AccountInfo } from "@azure/msal-browser";
import { RouterProvider, createMemoryRouter } from "react-router";
import { vi } from "vitest";
import { AuthContext } from "../../src/auth/authContext";
import type { AuthClient } from "../../src/auth/authClient";
import { routes } from "../../src/routes";
import { SessionContext, type CurrentUser } from "../../src/session/sessionContext";
import { allPermissions } from "./shellTestUtils";

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;

export const admin: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: [
    ...allPermissions,
    "taxRates.manage",
    "proceedsAccounts.manage",
    "categories.manage",
    "stockLocations.manage",
    "movementReasons.manage",
    "printers.manage",
    "cardTerminals.manage",
    "cardTerminals.pin.view",
  ] as CurrentUser["permissions"],
};

export const plainUser: CurrentUser = {
  ...admin,
  role: "User",
  permissions: ["sections.start.view", "sections.articles.view"] as CurrentUser["permissions"],
};

/** Local time, so the formatted stamps in the assertions do not depend on the time zone. */
export const at = (day: number, hour: number, minute: number) =>
  new Date(2026, 2, day, hour, minute).toISOString();

export const text = (element: Element) => (element.textContent ?? "").replace(/\s+/g, " ").trim();

export const json = (status: number, body: unknown, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });

export const notFound = () => new Response(null, { status: 404 });

/** Renders the real routes at `path` inside the shell, signed in as `user`. */
export function renderAt(path: string, user: CurrentUser = admin, entries: string[] = [path]) {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    logoutRedirect: vi.fn(),
  } as unknown as AuthClient;
  const router = createMemoryRouter(routes, {
    initialEntries: entries,
    initialIndex: entries.length - 1,
  });
  render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <RouterProvider router={router} />
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
  return router;
}
