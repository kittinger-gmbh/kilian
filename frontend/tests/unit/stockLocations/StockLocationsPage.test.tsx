import { MemoryRouter, Route, Routes } from "react-router";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import StockLocationDetailsPage from "../../../src/sections/admin/stockLocations/StockLocationDetailsPage";
import StockLocationsPage from "../../../src/sections/admin/stockLocations/StockLocationsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// Assumed contract (implemented by T031, binding texts from contracts/ui-routes.md#admin-lagerorte-and-bewegungsgründe):
//   - `StockLocationsPage` is the default export of sections/admin/stockLocations/StockLocationsPage.tsx; it reaches
//     the API only through global fetch: GET/POST /api/stock-locations, PUT …/{id} (rename), PUT …/{id}/active,
//     DELETE …/{id}, GET …/{id}/history.
//   - List: h1 "Lagerorte", search "Lagerorte suchen", switch "Deaktivierte anzeigen" (off on mount), add button
//     "Neuer Lagerort", table with Name and Aktionen. Deactivated rows carry the badge "Deaktiviert".
//   - Row actions "{name} bearbeiten", "{name} deaktivieren" / "{name} reaktivieren", "{name} löschen".
//   - Form dialog "Neuer Lagerort" / "Lagerort bearbeiten" with the textbox "Name" and "Speichern" / "Abbrechen".
//   - Confirmations are alertdialogs "Lagerort deaktivieren?", "Lagerort reaktivieren?", "Lagerort löschen?".
//   - Messages: `name: duplicate`, `hasStock {count}`, `inUse {count}` as in the "Messages" table (status "alert").

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

interface Location {
  id: string;
  name: string;
  isActive: boolean;
  etag: string;
}

const fetchMock = vi.fn();
let locations: Location[];

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

const location = (id: string, name: string, isActive = true): Location => ({
  id,
  name,
  isActive,
  etag: `"${id.replace(/\D/g, "").slice(-16).padStart(16, "0")}"`,
});

const problem = (status: number, body: Record<string, unknown>) =>
  new Response(JSON.stringify({ status, ...body }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });

/** Default fake server: lists `locations`, creates from POST bodies, deactivates and deletes on request. */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/stock-locations" && method === "POST") {
      const body = JSON.parse(init!.body as string) as { name: string };
      const created = location(
        `00000000-0000-0000-0000-00000000000${locations.length + 1}`,
        body.name.trim(),
      );
      locations.push(created);
      return Promise.resolve(json(201, created, { ETag: created.etag }));
    }
    if (url === "/api/stock-locations") {
      return Promise.resolve(json(200, locations));
    }
    const active = /^\/api\/stock-locations\/([^/]+)\/active$/.exec(url);
    if (active && method === "PUT") {
      const target = locations.find((l) => l.id === active[1])!;
      target.isActive = (JSON.parse(init!.body as string) as { isActive: boolean }).isActive;
      return Promise.resolve(json(200, target, { ETag: target.etag }));
    }
    if (/\/history$/.test(url)) {
      return Promise.resolve(json(200, []));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderPage() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <MemoryRouter>
          <StockLocationsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const statusRegion = () => screen.getByRole("status");
const alertRegion = () => screen.getByRole("alert");
const dialogNamed = (name: string) => screen.findByRole("alertdialog", { name });

describe("StockLocationsPage", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    // The server sorts by name; the page keeps that order.
    locations = [
      location("00000000-0000-0000-0000-000000000013", "Alt", false),
      location("00000000-0000-0000-0000-000000000012", "Laden"),
      location("00000000-0000-0000-0000-000000000011", "Lager Keller"),
    ];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });

  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists the locations by name and hides deactivated ones until the switch is on", async () => {
    renderPage();

    expect(await screen.findByRole("heading", { level: 1, name: "Lagerorte" })).toBeTruthy();
    const names = () =>
      within(screen.getByRole("table"))
        .getAllByRole("rowheader")
        .map((cell) => cell.querySelector("a")?.textContent?.trim());
    expect(names()).toEqual(["Laden", "Lager Keller"]);

    await userEvent.click(screen.getByRole("switch", { name: "Deaktivierte anzeigen" }));

    expect(names()).toEqual(["Alt", "Laden", "Lager Keller"]);
    expect(screen.getByText("Deaktiviert")).toBeTruthy();
  });

  it("filters by name ignoring capitalisation", async () => {
    renderPage();
    await screen.findByRole("table");

    await userEvent.type(screen.getByRole("searchbox", { name: "Lagerorte suchen" }), "KELLER");

    const rows = within(screen.getByRole("table")).getAllByRole("rowheader");
    expect(rows.map((cell) => cell.querySelector("a")?.textContent?.trim())).toEqual([
      "Lager Keller",
    ]);
  });

  it("adds a trimmed location from the dialog and announces it", async () => {
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Neuer Lagerort" }));
    const dialog = screen.getByRole("dialog", { name: "Neuer Lagerort" });

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "  Bruchlager  ");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    await waitFor(() =>
      expect(screen.queryByRole("dialog", { name: "Neuer Lagerort" })).toBeNull(),
    );
    expect(statusRegion().textContent).toContain("Bruchlager");
    const posted = fetchMock.mock.calls.find(
      ([, init]) => (init as RequestInit | undefined)?.method === "POST",
    );
    expect(JSON.parse((posted![1] as RequestInit).body as string)).toEqual({ name: "Bruchlager" });
  });

  it("refuses an empty name in the dialog without sending anything", async () => {
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Neuer Lagerort" }));
    const dialog = screen.getByRole("dialog", { name: "Neuer Lagerort" });

    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(within(dialog).getByText("Bitte geben Sie einen Namen ein.")).toBeTruthy();
    expect(
      fetchMock.mock.calls.some(([, init]) => (init as RequestInit | undefined)?.method === "POST"),
    ).toBe(false);
  });

  it("shows the duplicate message with the typed name when the server refuses the name", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (url === "/api/stock-locations" && init?.method === "POST") {
        return Promise.resolve(
          problem(409, { title: "Conflict", errors: { name: ["duplicate"] } }),
        );
      }
      return Promise.resolve(json(200, locations));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Neuer Lagerort" }));
    const dialog = screen.getByRole("dialog", { name: "Neuer Lagerort" });

    await userEvent.type(within(dialog).getByRole("textbox", { name: "Name" }), "laden");
    await userEvent.click(within(dialog).getByRole("button", { name: "Speichern" }));

    expect(await within(dialog).findByText("Es gibt bereits einen Lagerort „laden“.")).toBeTruthy();
  });

  it("deactivates after confirmation with If-Match from the row", async () => {
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Laden deaktivieren" }));
    const dialog = await dialogNamed("Lagerort deaktivieren?");

    await userEvent.click(within(dialog).getByRole("button", { name: "Deaktivieren" }));

    await waitFor(() => expect(statusRegion().textContent).toContain("Laden"));
    const put = fetchMock.mock.calls.find(([url]) => String(url).endsWith("/active"));
    expect((put![1] as RequestInit).headers).toMatchObject({ "If-Match": '"0000000000000012"' });
  });

  it("explains a refused deactivation that still has stock, with the count of articles", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (/\/active$/.test(url) && init?.method === "PUT") {
        return Promise.resolve(problem(409, { code: "hasStock", count: 3, title: "Conflict" }));
      }
      return Promise.resolve(json(200, locations));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Laden deaktivieren" }));
    const dialog = await dialogNamed("Lagerort deaktivieren?");

    await userEvent.click(within(dialog).getByRole("button", { name: "Deaktivieren" }));

    await waitFor(() =>
      expect(alertRegion().textContent).toContain(
        "Am Lagerort „Laden“ liegt noch Bestand von 3 Artikeln. Bitte zuerst umlagern oder korrigieren.",
      ),
    );
  });

  it("explains a refused delete that is still in use, with the count of movements", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "DELETE") {
        return Promise.resolve(problem(409, { code: "inUse", count: 2, title: "Conflict" }));
      }
      return Promise.resolve(json(200, locations));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Laden löschen" }));
    const dialog = await dialogNamed("Lagerort löschen?");

    await userEvent.click(within(dialog).getByRole("button", { name: "Endgültig löschen" }));

    await waitFor(() =>
      expect(alertRegion().textContent).toContain(
        "„Laden“ wird in 2 Lagerbewegungen verwendet und kann nicht gelöscht werden. Sie können ihn stattdessen deaktivieren.",
      ),
    );
  });

  it("explains a refused delete with inventory runs, with the count of runs", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "DELETE") {
        return Promise.resolve(
          problem(409, { code: "hasInventoryRuns", count: 3, title: "Conflict" }),
        );
      }
      return Promise.resolve(json(200, locations));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Laden löschen" }));
    const dialog = await dialogNamed("Lagerort löschen?");

    await userEvent.click(within(dialog).getByRole("button", { name: "Endgültig löschen" }));

    await waitFor(() =>
      expect(alertRegion().textContent).toContain(
        "„Laden“ kann nicht gelöscht werden: Es gibt 3 Inventuren an diesem Lagerort. Deaktivieren Sie ihn stattdessen.",
      ),
    );
  });

  it("uses the singular for exactly one inventory run", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "DELETE") {
        return Promise.resolve(
          problem(409, { code: "hasInventoryRuns", count: 1, title: "Conflict" }),
        );
      }
      return Promise.resolve(json(200, locations));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Laden löschen" }));
    const dialog = await dialogNamed("Lagerort löschen?");

    await userEvent.click(within(dialog).getByRole("button", { name: "Endgültig löschen" }));

    await waitFor(() =>
      expect(alertRegion().textContent).toContain(
        "„Laden“ kann nicht gelöscht werden: Es gibt 1 Inventur an diesem Lagerort. Deaktivieren Sie ihn stattdessen.",
      ),
    );
  });

  it("names the registers that keep a location from being deactivated", async () => {
    fetchMock.mockImplementation((url: string, init?: RequestInit) => {
      if (init?.method === "PUT") {
        return Promise.resolve(
          problem(409, {
            code: "usedByRegisters",
            names: ["Kassa 1", "Kassa 2"],
            title: "Conflict",
          }),
        );
      }
      return Promise.resolve(json(200, locations));
    });
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: "Laden deaktivieren" }));
    const dialog = await dialogNamed("Lagerort deaktivieren?");

    await userEvent.click(within(dialog).getByRole("button", { name: "Deaktivieren" }));

    await waitFor(() =>
      expect(alertRegion().textContent).toContain(
        "Der Lagerort wird von den Kassen Kassa 1, Kassa 2 verwendet.",
      ),
    );
  });

  it("has no axe violations with the list and with the dialog open", async () => {
    const { container } = renderPage();
    await screen.findByRole("table");

    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(screen.getByRole("button", { name: "Neuer Lagerort" }));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("StockLocationDetailsPage", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation((url: string) => {
      if (/\/history$/.test(url)) {
        return Promise.resolve(json(200, []));
      }
      return Promise.resolve(
        json(
          200,
          {
            id: "00000000-0000-0000-0000-000000000012",
            name: "Laden",
            isActive: false,
            etag: '"0000000000000012"',
            created: { at: "2026-03-14T09:26:53Z", by: "Erika Muster" },
            lastChanged: { at: "2026-03-14T09:30:00Z", by: "Erika Muster" },
          },
          { ETag: '"0000000000000012"' },
        ),
      );
    });
  });

  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the name, the status, the stamps and the history", async () => {
    const client = {
      acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
      loginRedirect: vi.fn(),
    } as unknown as AuthClient;
    const { container } = render(
      <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
        <SessionContext.Provider value={{ user, reload: async () => {} }}>
          <MemoryRouter initialEntries={["/admin/lagerorte/00000000-0000-0000-0000-000000000012"]}>
            <Routes>
              <Route path="/admin/lagerorte/:id" element={<StockLocationDetailsPage />} />
            </Routes>
          </MemoryRouter>
        </SessionContext.Provider>
      </AuthContext.Provider>,
    );

    expect(await screen.findByRole("heading", { level: 1, name: /Laden/ })).toBeTruthy();
    // The badge next to the heading and the status value both read "Deaktiviert".
    expect(screen.getAllByText("Deaktiviert").length).toBeGreaterThan(0);
    expect(screen.getByText("Status")).toBeTruthy();
    expect(screen.getByRole("heading", { name: "Verlauf" })).toBeTruthy();
    expect((await axe(container)).violations).toEqual([]);
  });
});
