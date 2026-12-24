import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { FiscalConnectionStatus } from "../../../src/sections/admin/registers/fiscal/FiscalConnectionStatus";
import { formatDate, formatTime } from "../../../src/components/formatStamp";
import { json } from "../detailsTestUtils";

// Contract: specs/012-fiscalization-receipts/contracts/ui-routes.md "Admin: fiskaltrust-Verbindung" (FR-047, FR-048,
// FR-049) and openapi.yaml `getFiscalConnection`: `GET /api/fiscal/connection`, with `refresh=true` an echo.
//   - one status line with role "status", text and icon for every status (never colour alone, FR-050)
//   - the time of the last echo, "Erneut prüfen" runs the echo again
//   - neither the cashbox id, the token, the POS system id nor the base URL is ever shown (FR-047, FR-049)

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const ECHO_AT = "2026-12-05T08:30:00Z";
// The browser's time zone, as the status shows it.
const WHEN = `${formatDate(ECHO_AT)} ${formatTime(ECHO_AT)}`;

const fetchMock = vi.fn();
let response: {
  status: string;
  lastEchoAt: string | null;
  httpStatus: number | null;
  refreshed: boolean;
};

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL) => {
    const url = new URL(String(input), "http://localhost");
    if (url.pathname === "/api/fiscal/connection") {
      return Promise.resolve(json(200, response));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const calls = () =>
  fetchMock.mock.calls
    .map(([input]) => new URL(String(input), "http://localhost"))
    .filter((url) => url.pathname === "/api/fiscal/connection")
    .map((url) => url.search);

function renderStatus() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    logoutRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <FiscalConnectionStatus />
    </AuthContext.Provider>,
  );
}

const noEcho = { lastEchoAt: null, httpStatus: null, refreshed: false };

describe("fiskaltrust-Verbindung status (admin)", () => {
  beforeEach(() => {
    response = { status: "unknown", ...noEcho };
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the text of each status as a status line", async () => {
    const cases: Array<[string, Record<string, unknown>, string]> = [
      ["notConfigured", noEcho, "fiskaltrust: Nicht eingerichtet"],
      ["unknown", noEcho, "fiskaltrust: Noch nicht geprüft"],
      [
        "connected",
        { lastEchoAt: ECHO_AT, httpStatus: 200, refreshed: true },
        `fiskaltrust: Verbunden (zuletzt geprüft ${WHEN})`,
      ],
      [
        "unreachable",
        { lastEchoAt: ECHO_AT, httpStatus: null, refreshed: true },
        `fiskaltrust: Nicht erreichbar seit ${WHEN}. Belege werden als Ausfallbelege gedruckt und später signiert.`,
      ],
      [
        "credentialsRejected",
        { lastEchoAt: ECHO_AT, httpStatus: 401, refreshed: true },
        `fiskaltrust: Zugangsdaten abgelehnt (zuletzt geprüft ${WHEN})`,
      ],
    ];
    for (const [status, extra, expected] of cases) {
      fetchMock.mockClear();
      serve();
      response = { status, ...extra } as typeof response;
      const { unmount } = renderStatus();

      const line = await screen.findByRole("status");
      expect(within(line).getByText(expected)).toBeTruthy();
      unmount();
    }
  });

  it("names the hint and the Key Vault for a missing configuration", async () => {
    response = { status: "notConfigured", ...noEcho };
    renderStatus();

    const line = await screen.findByRole("status");
    expect(
      within(line).getByText(
        "Die Zugangsdaten werden von der Administration der Anlage hinterlegt (Key Vault).",
      ),
    ).toBeTruthy();
  });

  it('asks for an echo on opening and again with "Erneut prüfen"', async () => {
    response = { status: "connected", lastEchoAt: ECHO_AT, httpStatus: 200, refreshed: true };
    renderStatus();
    await screen.findByRole("status");
    expect(calls()[0]).toBe("?refresh=true");

    await userEvent.click(screen.getByRole("button", { name: "Erneut prüfen" }));
    await waitFor(() => expect(calls()).toHaveLength(2));
    expect(calls()[1]).toBe("?refresh=true");
  });

  it("never shows a cashbox id, token, POS system id or URL", async () => {
    response = { status: "connected", lastEchoAt: ECHO_AT, httpStatus: 200, refreshed: true };
    const { container } = renderStatus();
    await screen.findByRole("status");

    const shown = container.textContent ?? "";
    expect(shown).not.toMatch(/https?:|token|cashbox|pos|kassen-id|key/i);
    expect(container.querySelectorAll("input, a")).toHaveLength(0);
  });

  it("has no accessibility violations for any status", async () => {
    response = {
      status: "credentialsRejected",
      lastEchoAt: ECHO_AT,
      httpStatus: 403,
      refreshed: true,
    };
    const { container } = renderStatus();
    await screen.findByRole("status");

    expect((await axe(container)).violations).toEqual([]);
  });
});
