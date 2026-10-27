import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo, AuthenticationResult } from "@azure/msal-browser";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AuthGate } from "../../src/auth/AuthGate";
import type { AuthClient } from "../../src/auth/authClient";

const account = {
  homeAccountId: "h",
  localAccountId: "l",
  environment: "e",
  tenantId: "t",
  username: "u@example.test",
  name: "Erika Muster",
} as AccountInfo;

function fakeClient(overrides: Partial<AuthClient> = {}): AuthClient {
  return {
    handleRedirectPromise: vi.fn().mockResolvedValue(null),
    getAllAccounts: vi.fn().mockReturnValue([]),
    setActiveAccount: vi.fn(),
    loginRedirect: vi.fn().mockResolvedValue(undefined),
    logoutRedirect: vi.fn().mockResolvedValue(undefined),
    acquireTokenSilent: vi.fn(),
    ...overrides,
  };
}

function redirectResult(state: string): AuthenticationResult {
  return { account, accessToken: "x", state } as AuthenticationResult;
}

const scopes = ["api://x/access_as_user"];

function renderGate(client: AuthClient) {
  return render(
    <AuthGate client={client} scopes={scopes}>
      <p>Geheimer Inhalt</p>
    </AuthGate>,
  );
}

describe("AuthGate", () => {
  beforeEach(() => {
    window.history.replaceState(null, "", "/");
  });

  it("renders only the loading text until the redirect promise has completed", async () => {
    let resolve!: (value: AuthenticationResult | null) => void;
    const client = fakeClient({
      handleRedirectPromise: vi.fn(
        () => new Promise<AuthenticationResult | null>((r) => (resolve = r)),
      ),
      getAllAccounts: vi.fn().mockReturnValue([account]),
    });
    renderGate(client);

    expect(screen.getByText("Wird geladen …")).toBeTruthy();
    expect(screen.queryByText("Geheimer Inhalt")).toBeNull();

    resolve(null);
    expect(await screen.findByText("Geheimer Inhalt")).toBeTruthy();
  });

  it("starts loginRedirect with the requested path when there is no account", async () => {
    window.history.replaceState(null, "", "/artikelverwaltung?x=1");
    const client = fakeClient();
    renderGate(client);

    await waitFor(() => expect(client.loginRedirect).toHaveBeenCalledOnce());
    expect(client.loginRedirect).toHaveBeenCalledWith({
      scopes,
      state: "/artikelverwaltung?x=1",
    });
    expect(screen.queryByText("Geheimer Inhalt")).toBeNull();
    expect(screen.getByText("Wird geladen …")).toBeTruthy();
  });

  it("restores a local path after the redirect", async () => {
    const client = fakeClient({
      handleRedirectPromise: vi.fn().mockResolvedValue(redirectResult("/artikelverwaltung")),
    });
    renderGate(client);

    expect(await screen.findByText("Geheimer Inhalt")).toBeTruthy();
    expect(window.location.pathname).toBe("/artikelverwaltung");
    expect(client.loginRedirect).not.toHaveBeenCalled();
  });

  it.each(["https://evil.example/", "//evil.example", "/\\evil.example", ""])(
    "ignores the non-local return path %j and uses /start",
    async (state) => {
      const client = fakeClient({
        handleRedirectPromise: vi.fn().mockResolvedValue(redirectResult(state)),
      });
      renderGate(client);

      expect(await screen.findByText("Geheimer Inhalt")).toBeTruthy();
      expect(window.location.pathname).toBe("/start");
      expect(window.location.hostname).not.toBe("evil.example");
    },
  );

  it("shows a German error page with a sign-in-again button when Entra returns an error", async () => {
    const client = fakeClient({
      handleRedirectPromise: vi.fn().mockRejectedValue(new Error("access_denied")),
    });
    renderGate(client);

    expect(
      await screen.findByRole("heading", { level: 1, name: "Etwas ist schiefgelaufen" }),
    ).toBeTruthy();
    expect(screen.queryByText("Geheimer Inhalt")).toBeNull();

    await userEvent.click(screen.getByRole("button", { name: "Erneut anmelden" }));
    expect(client.loginRedirect).toHaveBeenCalledOnce();
  });
});
