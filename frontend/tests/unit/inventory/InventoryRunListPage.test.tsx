import { MemoryRouter, Route, Routes } from "react-router";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { InventoryRunListPage } from "../../../src/sections/inventory/InventoryRunListPage";
import { formatEuro } from "../../../src/sections/articles/formatEuro";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { chooseOption } from "../selectHelpers";
import { setViewport } from "../shellTestUtils";

// Contract (specs/007-inventur/contracts/ui-routes.md, "Run list"):
//   - Admin (`inventory.manage`) sees all runs; columns Stichtag, Lagerort, Artikel, Inventurwert, Status, Aktionen.
//   - Status texts "Offen", "Geschlossen", "Ausgebucht". The name of a row action names the run:
//     "Inventur {Lagerort} zum {dd.MM.yyyy}".
//   - Pencil link to the capture page (open); eye link "… ansehen" to the evaluation (closed and booked).
//   - Deactivate icon "… schließen" on open runs only; disabled before the day after the Stichtag, with the
//     hint "Schließen ist ab dem {dd.MM.yyyy} möglich.". The day comes from the server's `closableFrom`
//     (T071): the browser date is not used to decide (see the tests at the end of the Admin block).
//   - Reactivate icon "… wieder öffnen" on closed runs only.
//   - Confirmations are alert dialogs; success and failure go to the status bar.
//   - User: no add button, no close or reopen actions; the server already limits the list to open runs.

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const admin: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: ["sections.inventory.view", "inventory.view", "inventory.count", "inventory.manage"],
};
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000002",
  displayName: "Ben Nutzer",
  role: "User",
  permissions: ["sections.inventory.view", "inventory.view", "inventory.count"],
};

interface Run {
  id: string;
  location: { id: string; name: string; isActive: boolean };
  inventoryDate: string;
  status: "open" | "closed" | "booked";
  articleCount: number;
  inventoryValue: number;
  /** The day after `inventoryDate`, computed by the server (shop time). */
  closableFrom: string;
  etag: string;
}

/** `yyyy-MM-dd` of today plus `offset` days, in the browser's time zone (the page uses the same). */
function isoDay(offset: number): string {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** The day after a `yyyy-MM-dd` day. */
function dayAfter(iso: string): string {
  const [year, month, day] = iso.split("-").map(Number);
  return new Date(Date.UTC(year!, month! - 1, day! + 1)).toISOString().slice(0, 10);
}

/** `yyyy-MM-dd` as `dd.MM.yyyy`. */
const deDate = (iso: string) => {
  const [year, month, day] = iso.split("-");
  return `${day}.${month}.${year}`;
};

const runName = (run: Run) => `Inventur ${run.location.name} zum ${deDate(run.inventoryDate)}`;

const fetchMock = vi.fn();
let runs: Run[];
let locations: { id: string; name: string; isActive: boolean }[];
let version: number;
/** Answers the next POST /api/inventory-runs with this status and body instead of creating a run. */
let createRefusal: { status: number; body: unknown } | null;

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json", ...headers },
  });
}

function calls(method: string) {
  return fetchMock.mock.calls.filter(
    ([, init]) => ((init as RequestInit | undefined)?.method ?? "GET") === method,
  );
}

/** Fake server: lists `runs`, creates runs, and answers close and reopen (honouring If-Match). */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    if (url === "/api/stock-locations") {
      return Promise.resolve(json(200, locations));
    }
    if (url === "/api/inventory-runs" && method === "GET") {
      return Promise.resolve(json(200, runs));
    }
    if (url === "/api/inventory-runs" && method === "POST") {
      if (createRefusal) {
        return Promise.resolve(json(createRefusal.status, createRefusal.body));
      }
      const body = JSON.parse(init!.body as string) as {
        locationId: string;
        inventoryDate: string;
      };
      const location = locations.find((l) => l.id === body.locationId)!;
      const created: Run = {
        id: "r-new",
        location,
        inventoryDate: body.inventoryDate,
        status: "open",
        articleCount: 0,
        inventoryValue: 0,
        closableFrom: dayAfter(body.inventoryDate),
        etag: '"r-new-v1"',
      };
      runs.push(created);
      return Promise.resolve(json(201, created, { ETag: created.etag }));
    }
    const match = /^\/api\/inventory-runs\/([^/]+)\/(close|reopen)$/.exec(url);
    if (match && method === "POST") {
      const target = runs.find((r) => r.id === match[1]);
      if (!target) return Promise.resolve(json(404, { status: 404, traceId: "t" }));
      const ifMatch = (init!.headers as Record<string, string>)["If-Match"];
      if (ifMatch !== target.etag) return Promise.resolve(json(412, { status: 412, traceId: "t" }));
      target.status = match[2] === "close" ? "closed" : "open";
      target.etag = `"${target.id}-v${++version}"`;
      return Promise.resolve(json(200, target, { ETag: target.etag }));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function renderPage(current: CurrentUser) {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user: current, reload: async () => {} }}>
        <MemoryRouter initialEntries={["/inventur"]}>
          <Routes>
            <Route path="/inventur" element={<InventoryRunListPage />} />
            <Route path="/inventur/:id" element={<h1>Erfassung</h1>} />
          </Routes>
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

const pastOpen = (): Run => ({
  id: "r-open",
  location: { id: "s1", name: "Laden", isActive: true },
  inventoryDate: isoDay(-2),
  status: "open",
  articleCount: 3,
  inventoryValue: 120.5,
  closableFrom: isoDay(-1),
  etag: '"r-open-v1"',
});
const todayOpen = (): Run => ({
  id: "r-today",
  location: { id: "s2", name: "Lager", isActive: true },
  inventoryDate: isoDay(0),
  status: "open",
  articleCount: 0,
  inventoryValue: 0,
  closableFrom: isoDay(1),
  etag: '"r-today-v1"',
});
const closed = (): Run => ({
  id: "r-closed",
  location: { id: "s3", name: "Regal", isActive: true },
  inventoryDate: isoDay(-30),
  status: "closed",
  articleCount: 7,
  inventoryValue: 980,
  closableFrom: isoDay(-29),
  etag: '"r-closed-v1"',
});
const booked = (): Run => ({
  id: "r-booked",
  location: { id: "s4", name: "Hof", isActive: true },
  inventoryDate: isoDay(-60),
  status: "booked",
  articleCount: 2,
  inventoryValue: 15,
  closableFrom: isoDay(-59),
  etag: '"r-booked-v1"',
});

const closeBtn = (run: Run) => screen.getByRole("button", { name: `${runName(run)} schließen` });
const reopenBtn = (run: Run) =>
  screen.getByRole("button", { name: `${runName(run)} wieder öffnen` });
const statusRegion = () => screen.getByRole("status");
const dialogEl = () => screen.findByRole("alertdialog");

async function confirm(label: string) {
  const dialog = await dialogEl();
  await userEvent.click(within(dialog).getByRole("button", { name: label }));
}

describe("InventoryRunListPage: Admin (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    version = 1;
    createRefusal = null;
    runs = [pastOpen(), todayOpen(), closed(), booked()];
    locations = [
      { id: "s1", name: "Laden", isActive: true },
      { id: "s2", name: "Lager", isActive: true },
      { id: "s3", name: "Regal", isActive: true },
      { id: "s4", name: "Hof", isActive: true },
      { id: "s5", name: "Keller", isActive: true },
    ];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the title, the add button and the columns Stichtag, Lagerort, Artikel, Inventurwert, Status, Aktionen", async () => {
    renderPage(admin);

    expect(await screen.findByRole("heading", { level: 1, name: "Inventur" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Neue Inventur" })).toBeTruthy();
    await screen.findByRole("table");
    expect(screen.getAllByRole("columnheader").map((h) => h.textContent)).toEqual([
      "Stichtag",
      "Lagerort",
      "Artikel",
      "Inventurwert",
      "Status",
      "Aktionen",
    ]);
  });

  it("lists every run with the date, location, article count, value and status text", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });

    const row = screen.getByRole("row", { name: /Laden/ });
    expect(within(row).getByText(deDate(isoDay(-2)))).toBeTruthy();
    expect(within(row).getByText("3")).toBeTruthy();
    expect(row.textContent).toContain(formatEuro(120.5));
    expect(within(row).getByText("Offen")).toBeTruthy();
    expect(screen.getByRole("row", { name: /Regal/ }).textContent).toContain("Geschlossen");
    expect(screen.getByRole("row", { name: /Hof/ }).textContent).toContain("Ausgebucht");
  });

  it("links open runs to the capture page with the pencil, and closed and booked runs to the evaluation with the eye", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });

    expect(
      screen.getByRole("link", { name: `${runName(pastOpen())} öffnen` }).getAttribute("href"),
    ).toBe("/inventur/r-open");
    expect(
      screen.getByRole("link", { name: `${runName(closed())} ansehen` }).getAttribute("href"),
    ).toBe("/inventur/r-closed/auswertung");
    expect(
      screen.getByRole("link", { name: `${runName(booked())} ansehen` }).getAttribute("href"),
    ).toBe("/inventur/r-booked/auswertung");
    expect(screen.queryByRole("link", { name: `${runName(closed())} öffnen` })).toBeNull();
    expect(screen.queryByRole("link", { name: `${runName(booked())} öffnen` })).toBeNull();
  });

  it("offers close on open runs and reopen on closed runs only, none on booked runs", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });

    expect(closeBtn(pastOpen())).toBeTruthy();
    expect(reopenBtn(closed())).toBeTruthy();
    expect(screen.queryByRole("button", { name: `${runName(booked())} schließen` })).toBeNull();
    expect(screen.queryByRole("button", { name: `${runName(booked())} wieder öffnen` })).toBeNull();
    expect(screen.queryByRole("button", { name: `${runName(closed())} schließen` })).toBeNull();
  });

  it("disables close on the Stichtag itself with the hint naming the first closable day", async () => {
    renderPage(admin);
    const button = await screen.findByRole("button", { name: `${runName(todayOpen())} schließen` });

    expect(button.getAttribute("aria-disabled")).toBe("true");
    const described = button.getAttribute("aria-describedby");
    expect(described).toBeTruthy();
    expect(document.getElementById(described!)?.textContent).toBe(
      `Schließen ist ab dem ${deDate(isoDay(1))} möglich.`,
    );
    await userEvent.click(button);
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(calls("POST")).toHaveLength(0);
  });

  it("decides close by the server's closableFrom: a run dated two days ago is not closable before its closableFrom", async () => {
    // The browser date says closable (the Stichtag is two days back); the server says the day is still ahead.
    runs = [{ ...pastOpen(), closableFrom: isoDay(3) }];
    renderPage(admin);
    const button = await screen.findByRole("button", { name: `${runName(pastOpen())} schließen` });

    expect(button.getAttribute("aria-disabled")).toBe("true");
    const described = button.getAttribute("aria-describedby");
    expect(document.getElementById(described!)?.textContent).toBe(
      `Schließen ist ab dem ${deDate(isoDay(3))} möglich.`,
    );
    await userEvent.click(button);
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(calls("POST")).toHaveLength(0);
  });

  it("decides close by the server's closableFrom: a run dated today is closable when the server says so", async () => {
    // The browser date says not closable (the Stichtag is today); the server says the day has come.
    runs = [{ ...todayOpen(), closableFrom: isoDay(0) }];
    renderPage(admin);
    const button = await screen.findByRole("button", { name: `${runName(todayOpen())} schließen` });

    expect(button.getAttribute("aria-disabled")).not.toBe("true");
    await userEvent.click(button);
    expect(await dialogEl()).toBeTruthy();
  });

  it("confirms close with the effect, sends If-Match and reports in the status bar", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });

    await userEvent.click(closeBtn(pastOpen()));
    const dialog = await dialogEl();
    expect(within(dialog).getByText(`${runName(pastOpen())} schließen?`)).toBeTruthy();
    expect(dialog.textContent).toContain(
      "Danach kann nicht mehr gezählt werden, bis die Inventur wieder geöffnet wird.",
    );
    await confirm("Schließen");

    await waitFor(() =>
      expect(statusRegion().textContent).toContain(`${runName(pastOpen())} geschlossen.`),
    );
    const [url, init] = calls("POST")[0] as [string, RequestInit];
    expect(url).toBe("/api/inventory-runs/r-open/close");
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"r-open-v1"');
    await waitFor(() =>
      expect(
        screen.getByRole("link", { name: `${runName(pastOpen())} ansehen` }).getAttribute("href"),
      ).toBe("/inventur/r-open/auswertung"),
    );
    expect(screen.getByRole("row", { name: /Laden/ }).textContent).toContain("Geschlossen");
  });

  it("confirms reopen in the green dialog and reports in the status bar", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Regal/ });

    await userEvent.click(reopenBtn(closed()));
    const dialog = await dialogEl();
    expect(within(dialog).getByText(`${runName(closed())} wieder öffnen?`)).toBeTruthy();
    await confirm("Wieder öffnen");

    await waitFor(() =>
      expect(statusRegion().textContent).toContain(`${runName(closed())} wieder geöffnet.`),
    );
    expect(calls("POST")[0]![0]).toBe("/api/inventory-runs/r-closed/reopen");
  });

  it("cancelling a confirmation sends nothing", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });

    await userEvent.click(closeBtn(pastOpen()));
    const dialog = await dialogEl();
    await userEvent.click(within(dialog).getByRole("button", { name: "Abbrechen" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).toBeNull());
    expect(calls("POST")).toHaveLength(0);
  });

  it("creates a run from the dialog and opens its capture page", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });

    await userEvent.click(screen.getByRole("button", { name: "Neue Inventur" }));
    const dialog = await screen.findByRole("dialog", { name: "Neue Inventur" });
    await chooseOption(within(dialog).getByRole("combobox", { name: /Lagerort/ }), "Keller");
    fireEvent.change(within(dialog).getByLabelText("Stichtag"), {
      target: { value: isoDay(-5) },
    });
    await userEvent.click(within(dialog).getByRole("button", { name: "Anlegen" }));

    expect(await screen.findByRole("heading", { level: 1, name: "Erfassung" })).toBeTruthy();
    const [url, init] = calls("POST")[0] as [string, RequestInit];
    expect(url).toBe("/api/inventory-runs");
    expect(JSON.parse(init.body as string)).toEqual({
      locationId: "s5",
      inventoryDate: isoDay(-5),
    });
  });

  it("shows the existing run at the location as soon as it is chosen and sends nothing", async () => {
    renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });

    await userEvent.click(screen.getByRole("button", { name: "Neue Inventur" }));
    const dialog = await screen.findByRole("dialog", { name: "Neue Inventur" });
    await chooseOption(within(dialog).getByRole("combobox", { name: /Lagerort/ }), "Laden");

    expect(
      within(dialog).getByText(
        `Für „Laden“ gibt es bereits die Inventur zum ${deDate(isoDay(-2))}.`,
      ),
    ).toBeTruthy();
    await userEvent.click(within(dialog).getByRole("button", { name: "Anlegen" }));

    expect(calls("POST")).toHaveLength(0);
    expect(screen.queryByRole("heading", { level: 1, name: "Erfassung" })).toBeNull();
    expect(
      within(dialog).getByText(
        `Für „Laden“ gibt es bereits die Inventur zum ${deDate(isoDay(-2))}.`,
      ),
    ).toBeTruthy();
  });

  it("has no axe violations on the list, in the dialog and in a confirmation", async () => {
    const { container } = renderPage(admin);
    await screen.findByRole("row", { name: /Laden/ });
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(closeBtn(pastOpen()));
    await dialogEl();
    expect((await axe(container)).violations).toEqual([]);
  });
});

describe("InventoryRunListPage: User (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    version = 1;
    createRefusal = null;
    runs = [pastOpen()];
    locations = [];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows only the open runs the server returns, linked to the capture page", async () => {
    renderPage(user);

    const link = await screen.findByRole("link", { name: `${runName(pastOpen())} öffnen` });
    expect(link.getAttribute("href")).toBe("/inventur/r-open");
    expect(screen.queryByRole("row", { name: /Geschlossen/ })).toBeNull();
  });

  it("has no add button and no close or reopen actions", async () => {
    renderPage(user);
    await screen.findByRole("row", { name: /Laden/ });

    expect(screen.queryByRole("button", { name: "Neue Inventur" })).toBeNull();
    expect(screen.queryByRole("button", { name: `${runName(pastOpen())} schließen` })).toBeNull();
    expect(screen.queryByRole("button", { name: /wieder öffnen/ })).toBeNull();
  });

  it("says that no run is open when the server returns none", async () => {
    runs = [];
    renderPage(user);

    expect(await screen.findByText("Zurzeit ist keine Inventur geöffnet.")).toBeTruthy();
    expect(screen.queryByRole("table")).toBeNull();
  });

  it("has no axe violations", async () => {
    const { container } = renderPage(user);
    await screen.findByRole("row", { name: /Laden/ });
    expect((await axe(container)).violations).toEqual([]);
  });
});

describe("InventoryRunListPage: empty list for an Admin (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    version = 1;
    createRefusal = null;
    runs = [];
    locations = [];
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("says that no run has been created yet", async () => {
    renderPage(admin);

    expect(await screen.findByText("Noch keine Inventur angelegt.")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Neue Inventur" })).toBeTruthy();
  });
});
