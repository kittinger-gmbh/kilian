import { render } from "@testing-library/react";
import type { AccountInfo } from "@azure/msal-browser";
import { RouterProvider, createMemoryRouter } from "react-router";
import { vi } from "vitest";
import { AuthContext } from "../../src/auth/authContext";
import type { AuthClient } from "../../src/auth/authClient";
import { routes } from "../../src/routes";
import { SessionContext, type CurrentUser } from "../../src/session/sessionContext";

/** jsdom has no matchMedia; report a phone or desktop viewport. */
export function setViewport(phone: boolean) {
  // jsdom has no HTMLDialogElement.showModal/close either.
  HTMLDialogElement.prototype.showModal = function showModal(this: HTMLDialogElement) {
    this.setAttribute("open", "");
  };
  HTMLDialogElement.prototype.close = function close(this: HTMLDialogElement) {
    if (this.hasAttribute("open")) {
      this.removeAttribute("open");
      this.dispatchEvent(new Event("close"));
    }
  };
  window.matchMedia = ((query: string) => ({
    matches: phone,
    media: query,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    onchange: null,
    dispatchEvent: () => false,
  })) as unknown as typeof window.matchMedia;
}

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;

/** The sign-out mock of the client used by the latest `renderApp` call. */
export const logoutRedirect = vi.fn();

export const allPermissions: CurrentUser["permissions"] = [
  "sections.start.view",
  "sections.articles.view",
  "sections.customers.view",
  "customers.view",
  "customers.edit",
  "customers.manage",
  "discountLevels.view",
  "discountLevels.manage",
  "sections.admin.view",
  "vendors.manage",
  "articles.view",
  "articles.edit",
  "articles.delete",
  "sections.pos.view",
  "pos.sell",
  "registers.view",
  "registers.manage",
  "fiscal.manage",
  "companyProfile.manage",
] as CurrentUser["permissions"];

export function renderApp(path: string, overrides: Partial<CurrentUser> = {}) {
  logoutRedirect.mockReset();
  const client = { logoutRedirect } as unknown as AuthClient;
  const user: CurrentUser = {
    id: "00000000-0000-0000-0000-000000000001",
    displayName: "Erika Muster",
    role: "Admin",
    permissions: allPermissions,
    ...overrides,
  };
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <RouterProvider router={router} />
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
  return router;
}
