import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract (specs/006-inventur/contracts/ui-routes.md, "Evaluation page" and "Run header"; tasks T063, T071):
//   - Admin actions at the top of `/inventur/{id}/auswertung` (permission `inventory.manage`):
//       open run   → "Inventur schließen" (disabled with the hint "Schließen ist ab dem {dd.MM.yyyy} möglich." before the
//                    server's `closableFrom`; the browser date is NOT used), confirm dialog "{Inventur} schließen?",
//                    body "Danach kann nicht mehr gezählt werden, bis die Inventur wieder geöffnet wird.", confirm "Schließen";
//       closed run → "Wieder öffnen" (reopen dialog, see ReopenDialog.test.tsx) and the "Differenzen ausbuchen" button
//                    (booking dialog, see BookingDialog.test.tsx);
//       booked     → no close, reopen or booking action; the header shows "Ausgebucht" and the link
//                    "Zur Korrektur vom {dd.MM.yyyy}, {HH:mm}" to the movement.
//   - Booked runs show the columns "Bestand alt", "Bestand neu", "Korrektur" instead of "Bestand", "Gezählt", "Differenz".
//   - Success messages: "{Inventur} geschlossen.", "{Inventur} wieder geöffnet.",
//     "Differenzen ausgebucht: {n} Artikel korrigiert."
//   - Booking: POST …/book with { expectedArticleCount, expectedValueChange } and If-Match; 409 `bookingChanged` with
//     `preview` → the dialog shows the new numbers (BookingDialog.test.tsx).
//
// Note for the implementer: the run header (InventoryRunHeader, shared by both run pages) names its close button
// "Schließen" today. This page is specified with "Inventur schließen" (the name used here) and the header decides
// closability from `closableFrom` of the server (T071).

const RUN = "0195f6a0-0000-7000-8000-000000000010";
const LAGER = "00000000-0000-0000-0000-0000000000e1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const ARTICLE = "0195f6a0-0000-7000-8000-000000000101";
const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000c1";
const PATH = `/inventur/${RUN}/auswertung`;
/** The close button: "Inventur schließen" on this page; the run header names it "Schließen" (both names accepted). */
const CLOSE = /^(Inventur )?schließen$/i;

/** `yyyy-MM-dd` of today plus `offset` days, in the browser's time zone. */
function isoDay(offset: number): string {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** `yyyy-MM-dd` as `dd.MM.yyyy`. */
const deDate = (iso: string) => iso.split("-").reverse().join(".");

/** A local time of a `yyyy-MM-dd` day as an ISO string (the page formats in local time). */
function localStamp(iso: string, hour: number, minute: number, second: number): string {
  const [year, month, day] = iso.split("-").map(Number);
  return new Date(year!, month! - 1, day!, hour, minute, second).toISOString();
}

/** The Stichtag of this run: two days back, so the cutoff has passed. */
const DATE = isoDay(-2);
/** "Inventur {Lagerort} zum {dd.MM.yyyy}" */
const NAME = `Inventur Laden zum ${deDate(DATE)}`;

const stamp = { at: "2026-03-01T10:00:00Z", by: "Erika Muster" };

const inventoryAdmin: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: [
    "sections.inventory.view",
    "inventory.view",
    "inventory.count",
    "inventory.manage",
  ] as CurrentUser["permissions"],
};

/** The run as `GET /api/inventory-runs/{id}` answers it; `closableFrom` is the server's answer. */
function runOf(overrides: Record<string, unknown> = {}) {
  return {
    id: RUN,
    location: { id: LAGER, name: "Laden", isActive: true },
    inventoryDate: DATE,
    status: "open",
    articleCount: 1,
    inventoryValue: 12.6,
    etag: '"r1"',
    stichzeitpunkt: `${DATE}T23:59:59.9999999`,
    cutoffPassed: true,
    closableFrom: isoDay(-1),
    hasEntries: true,
    movement: null,
    created: stamp,
    lastChanged: stamp,
    booked: null,
    ...overrides,
  };
}

const SUMMARY = { articleCount: 1, countedValue: 12.6, stockValue: 0, differenceValue: 12.6 };

/** The evaluation of one counted article; booked runs answer `frozen` with the booking columns. */
function evaluationBody(frozen: boolean) {
  return {
    rows: [
      {
        article: {
          id: ARTICLE,
          name: "Kerzen Stumpen rot",
          manufacturerNumber: null,
          isActive: true,
          eans: [],
        },
        vendor: { id: frozen ? null : DEKOWELT, name: "Dekowelt" },
        calculationFactor: 2.5,
        unitValue: 4.2,
        valueBasis: "buyingPrice",
        stock: 0,
        counted: 3,
        difference: 3,
        countedValue: 12.6,
        valuations: [{ unitValue: 4.2, isAdjusted: false, counted: 3, countedValue: 12.6 }],
      },
    ],
    page: 1,
    pageSize: 50,
    pageCount: 1,
    matchCount: 1,
    totalCount: 1,
    stockAt: `${DATE}T23:59:59.9999999`,
    stockIsCurrent: false,
    frozen,
    summary: { shown: SUMMARY, all: SUMMARY },
    options: { vendors: [{ id: DEKOWELT, name: "Dekowelt" }], calculationFactors: [2.5] },
  };
}

/** What the fake server currently holds; tests change it before the page loads or from a POST answer. */
let current: {
  run: Record<string, unknown>;
  frozen: boolean;
  revaluation: { items: unknown[] };
  preview: unknown;
  post: (path: string, init: RequestInit) => Response;
};

let fetchMock: ReturnType<typeof vi.fn>;

function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname } = new URL(url, "http://localhost");
    const method = init?.method ?? "GET";
    if (pathname === "/api/stock-locations") {
      return Promise.resolve(json(200, [{ id: LAGER, name: "Laden", isActive: true }]));
    }
    if (pathname === `/api/inventory-runs/${RUN}` && method === "GET") {
      return Promise.resolve(json(200, current.run, { ETag: String(current.run.etag) }));
    }
    if (pathname === `/api/inventory-runs/${RUN}/evaluation`) {
      return Promise.resolve(json(200, evaluationBody(current.frozen)));
    }
    if (pathname === `/api/inventory-runs/${RUN}/revaluation`) {
      return Promise.resolve(json(200, current.revaluation));
    }
    if (pathname === `/api/inventory-runs/${RUN}/booking-preview`) {
      return Promise.resolve(json(200, current.preview));
    }
    if (method === "POST") {
      return Promise.resolve(current.post(pathname, init!));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** The POST requests sent so far: path and init. */
const posts = () =>
  fetchMock.mock.calls
    .map(([url, init]) => [new URL(String(url), "http://localhost").pathname, init] as const)
    .filter(([, init]) => (init as RequestInit | undefined)?.method === "POST");

const headerOf = (init: unknown, name: string) =>
  ((init as RequestInit).headers as Record<string, string>)[name];

const alertDialog = () => screen.findByRole("alertdialog");
/** The text of every status region (the status bar announces the results of the actions). */
const statusText = () =>
  screen
    .getAllByRole("status")
    .map((element) => element.textContent ?? "")
    .join(" ");

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
  current = {
    run: runOf(),
    frozen: false,
    revaluation: { items: [] },
    preview: { articleCount: 0, valueChange: 0, negativeStock: [] },
    post: () => new Response(null, { status: 404 }),
  };
  serve();
});

describe("Auswertung page, open run: close (admin)", () => {
  it("offers Inventur schließen, enabled once the server's closableFrom has come", async () => {
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    const close = screen.getByRole("button", { name: CLOSE });
    expect(close.getAttribute("aria-disabled")).not.toBe("true");
  });

  it("disables Inventur schließen by the server's closableFrom, not by the browser date", async () => {
    // The Stichtag lies two days back, so the browser would allow closing; the server says the day is still ahead.
    current.run = runOf({ closableFrom: isoDay(3) });
    renderAt(PATH, inventoryAdmin);
    const close = await screen.findByRole("button", { name: CLOSE });

    expect(close.getAttribute("aria-disabled")).toBe("true");
    const described = close.getAttribute("aria-describedby");
    expect(described).toBeTruthy();
    expect(document.getElementById(described!)?.textContent).toBe(
      `Schließen ist ab dem ${deDate(isoDay(3))} möglich.`,
    );
    await userEvent.click(close);
    expect(screen.queryByRole("alertdialog")).toBeNull();
    expect(posts()).toHaveLength(0);
  });

  it("confirms close with the effect, sends If-Match and reports in the status bar", async () => {
    current.post = (path) => {
      expect(path).toBe(`/api/inventory-runs/${RUN}/close`);
      current.run = runOf({ status: "closed", etag: '"r2"' });
      return json(200, current.run, { ETag: '"r2"' });
    };
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(screen.getByRole("button", { name: CLOSE }));
    const dialog = await alertDialog();
    expect(within(dialog).getByText(`${NAME} schließen?`)).toBeTruthy();
    expect(dialog.textContent).toContain(
      "Danach kann nicht mehr gezählt werden, bis die Inventur wieder geöffnet wird.",
    );
    await userEvent.click(within(dialog).getByRole("button", { name: "Schließen" }));

    await waitFor(() => expect(statusText()).toContain(`${NAME} geschlossen.`));
    expect(posts()).toHaveLength(1);
    expect(headerOf(posts()[0]![1], "If-Match")).toBe('"r1"');
    expect(screen.getByRole("button", { name: "Wieder öffnen" })).toBeTruthy();
  });
});

describe("Auswertung page, closed run (admin)", () => {
  beforeEach(() => {
    current.run = runOf({ status: "closed", closableFrom: isoDay(-1), etag: '"r1"' });
  });

  it("offers Wieder öffnen and Differenzen ausbuchen, and no close action", async () => {
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    expect(screen.getByRole("button", { name: "Wieder öffnen" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Differenzen ausbuchen" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: CLOSE })).toBeNull();
  });

  it("reopen shows the revaluation warning and sends If-Match", async () => {
    current.revaluation = {
      items: [
        {
          article: { id: "0195f6a0-0000-7000-8000-000000000031", name: "Teelicht weiß" },
          oldValuation: 0.5,
          newValuation: 0.4,
          entryCount: 1,
        },
      ],
    };
    current.post = (path) => {
      expect(path).toBe(`/api/inventory-runs/${RUN}/reopen`);
      current.run = runOf({ status: "open", etag: '"r2"' });
      return json(200, current.run, { ETag: '"r2"' });
    };
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(screen.getByRole("button", { name: "Wieder öffnen" }));
    const dialog = await alertDialog();
    expect(dialog.textContent).toContain(
      "Beim Wiederöffnen werden die Bewertungen folgender Artikel aktualisiert:",
    );
    expect(within(dialog).getByText("Teelicht weiß: 0,50 € → 0,40 € (1 Eintrag)")).toBeTruthy();
    await userEvent.click(within(dialog).getByRole("button", { name: "Wieder öffnen" }));

    await waitFor(() => expect(statusText()).toContain(`${NAME} wieder geöffnet.`));
    expect(headerOf(posts()[0]![1], "If-Match")).toBe('"r1"');
  });

  it("reopen without a changed valuation shows no warning", async () => {
    current.revaluation = { items: [] };
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(screen.getByRole("button", { name: "Wieder öffnen" }));
    const dialog = await alertDialog();
    expect(dialog.textContent).not.toContain("Beim Wiederöffnen werden die Bewertungen");
    await userEvent.click(within(dialog).getByRole("button", { name: "Abbrechen" }));
    expect(posts()).toHaveLength(0);
  });

  it("books the differences: the dialog shows the preview, sends the expectations and reports the count", async () => {
    current.preview = {
      articleCount: 3,
      valueChange: 13.1,
      negativeStock: [
        {
          article: { id: "0195f6a0-0000-7000-8000-000000000041", name: "Kerzenhalter Eiche" },
          lowestStock: -1,
        },
      ],
    };
    current.post = (path) => {
      expect(path).toBe(`/api/inventory-runs/${RUN}/book`);
      current.run = runOf({
        status: "booked",
        etag: '"r3"',
        booked: stamp,
        movement: {
          id: MOVEMENT,
          type: "correction",
          status: "finalized",
          createdAt: localStamp("2027-01-02", 10, 15, 0),
          effectiveAt: localStamp(DATE, 23, 59, 59),
          inventoryRun: {
            id: RUN,
            location: { id: LAGER, name: "Laden", isActive: true },
            inventoryDate: DATE,
          },
        },
      });
      current.frozen = true;
      return json(200, current.run, { ETag: '"r3"' });
    };
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(screen.getByRole("button", { name: "Differenzen ausbuchen" }));
    const dialog = await alertDialog();
    expect(dialog.textContent).toContain(
      "3 Artikel werden korrigiert. Der Bestandswert ändert sich um +13,10 €.",
    );
    expect(dialog.textContent).toContain("Danach kann die Inventur nicht mehr geöffnet werden.");
    expect(
      within(dialog).getByText(
        "Bei folgenden Artikeln wird der Bestand in „Laden“ durch spätere Bewegungen negativ:",
      ),
    ).toBeTruthy();
    expect(within(dialog).getByText("Kerzenhalter Eiche: niedrigster Bestand −1")).toBeTruthy();
    await userEvent.click(within(dialog).getByRole("button", { name: "Differenzen ausbuchen" }));

    await waitFor(() =>
      expect(statusText()).toContain("Differenzen ausgebucht: 3 Artikel korrigiert."),
    );
    expect(posts()).toHaveLength(1);
    expect(headerOf(posts()[0]![1], "If-Match")).toBe('"r1"');
    expect(JSON.parse((posts()[0]![1] as RequestInit).body as string)).toEqual({
      expectedArticleCount: 3,
      expectedValueChange: 13.1,
    });
  });

  it("bookingChanged replaces the numbers in the dialog and asks for a new confirmation", async () => {
    current.preview = { articleCount: 3, valueChange: 13.1, negativeStock: [] };
    current.post = () =>
      json(409, {
        status: 409,
        code: "bookingChanged",
        preview: { articleCount: 4, valueChange: 15.5, negativeStock: [] },
      });
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    await userEvent.click(screen.getByRole("button", { name: "Differenzen ausbuchen" }));
    const dialog = await alertDialog();
    await userEvent.click(within(dialog).getByRole("button", { name: "Differenzen ausbuchen" }));

    await waitFor(() =>
      expect(dialog.textContent).toContain(
        "4 Artikel werden korrigiert. Der Bestandswert ändert sich um +15,50 €.",
      ),
    );
    expect(dialog.textContent).toContain(
      "Die Zahlen haben sich geändert. Bitte erneut bestätigen.",
    );
    expect(posts()).toHaveLength(1);
  });

  it("has no axe violations on the closed run page", async () => {
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("Auswertung page, booked run (admin)", () => {
  beforeEach(() => {
    current.run = runOf({
      status: "booked",
      etag: '"r3"',
      booked: stamp,
      movement: {
        id: MOVEMENT,
        type: "correction",
        status: "finalized",
        createdAt: localStamp("2027-01-02", 10, 15, 0),
        effectiveAt: localStamp(DATE, 23, 59, 59),
        inventoryRun: {
          id: RUN,
          location: { id: LAGER, name: "Laden", isActive: true },
          inventoryDate: DATE,
        },
      },
    });
    current.frozen = true;
  });

  it("shows the badge Ausgebucht and the link to the correction", async () => {
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    expect(screen.getByText("Ausgebucht")).toBeTruthy();
    const link = screen.getByRole("link", {
      name: `Zur Korrektur vom ${deDate(DATE)}, 23:59`,
    });
    expect(link.getAttribute("href")).toContain(MOVEMENT);
  });

  it("shows the columns Bestand alt, Bestand neu and Korrektur instead of Bestand, Gezählt and Differenz", async () => {
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    const headers = within(screen.getByRole("table"))
      .getAllByRole("columnheader")
      .map((cell) => text(cell));
    expect(headers).toEqual(expect.arrayContaining(["Bestand alt", "Bestand neu", "Korrektur"]));
    expect(headers).not.toContain("Gezählt");
    expect(headers).not.toContain("Differenz");
  });

  it("offers no close, reopen or booking action", async () => {
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");

    expect(screen.queryByRole("button", { name: CLOSE })).toBeNull();
    expect(screen.queryByRole("button", { name: "Wieder öffnen" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Differenzen ausbuchen" })).toBeNull();
  });

  it("has no axe violations on the booked run page", async () => {
    renderAt(PATH, inventoryAdmin);
    await screen.findByText("Kerzen Stumpen rot");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
