import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Lagerbewegungen"; tasks T084):
//   - h1 "Lagerbewegungen"; filters Status, Art, Grund, Lagerort, Lieferant and "Filter zurücksetzen".
//   - h2 "Offen ({n})" (left out when empty), then h2 "Abgeschlossen", each a table: Nr. (link), Datum
//     (dd.MM.yyyy HH:mm), Art, Von, Nach, Grund, Menge; "Offen" adds Begonnen von and Zuletzt geändert von.
//   - reverted rows show the muted text "storniert" after the number.
//   - "Abgeschlossen" has the count line "{n} Lagerbewegungen" and pagination.
//   - empty: "Es gibt noch keine Lagerbewegungen." with links to the three entry pages;
//     no matches: "Keine Lagerbewegungen entsprechen den Filtern." + "Filter zurücksetzen".
//   - the filters live in the address; the list reads them from there.

const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const ALTLIEFERANT = "00000000-0000-0000-0000-0000000000a2";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const EINKAUF = "00000000-0000-7000-8000-000000000001";
const UMLAGERUNG = "00000000-0000-7000-8000-000000000002";
const BRUCH = "00000000-0000-0000-0000-0000000000b1";

const OPEN = "0195f6a0-0000-7000-8000-0000000000a1";
const DELIVERY = "0195f6a0-0000-7000-8000-0000000000a2";
const TRANSFER = "0195f6a0-0000-7000-8000-0000000000a3";
const CORRECTION = "0195f6a0-0000-7000-8000-0000000000a4";
const REVERTED = "0195f6a0-0000-7000-8000-0000000000a5";
const STORNO = "0195f6a0-0000-7000-8000-0000000000a6";

const openRow = {
  id: OPEN,
  number: 1042,
  type: "delivery",
  status: "draft",
  date: at(2, 14, 30),
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  sources: [],
  destinations: [{ id: REGAL, name: "Regal", isActive: true }],
  totalQuantity: 2,
  createdBy: "Erika Muster",
  lastChangedBy: "Max Mustermann",
  etag: '"o1"',
};

const deliveryRow = {
  id: DELIVERY,
  number: 1041,
  type: "delivery",
  status: "finalized",
  date: at(1, 9, 0),
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  sources: [],
  destinations: [
    { id: REGAL, name: "Regal", isActive: true },
    { id: KELLER, name: "Keller", isActive: true },
  ],
  totalQuantity: 12,
  etag: '"d1"',
};

const transferRow = {
  id: TRANSFER,
  number: 1043,
  type: "transfer",
  status: "finalized",
  date: at(3, 8, 15),
  reason: { id: UMLAGERUNG, name: "Umlagerung", fixedKind: "transfer" },
  sources: [{ id: REGAL, name: "Regal", isActive: true }],
  destinations: [{ id: KELLER, name: "Keller", isActive: true }],
  totalQuantity: 3,
  etag: '"t1"',
};

const correctionRow = {
  id: CORRECTION,
  number: 1044,
  type: "correction",
  status: "finalized",
  date: at(4, 10, 5),
  reason: { id: BRUCH, name: "Bruch", fixedKind: null },
  sources: [{ id: REGAL, name: "Regal", isActive: true }],
  destinations: [],
  totalQuantity: 1,
  etag: '"c1"',
};

const revertedRow = {
  id: REVERTED,
  number: 1045,
  type: "delivery",
  status: "finalized",
  date: at(5, 11, 0),
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: ALTLIEFERANT, name: "Altlieferant", isActive: false },
  sources: [],
  destinations: [{ id: REGAL, name: "Regal", isActive: true }],
  totalQuantity: 4,
  revertedBy: { id: STORNO, number: 1046, status: "draft" },
  etag: '"r1"',
};

const vendors = [
  {
    id: DEKOWELT,
    name: "Dekowelt",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v1"',
  },
  {
    id: ALTLIEFERANT,
    name: "Altlieferant",
    calculationFactor: 2,
    isActive: false,
    activeArticleCount: 0,
    etag: '"v2"',
  },
];
const locations = [
  { id: REGAL, name: "Regal", isActive: true, etag: '"l1"' },
  { id: KELLER, name: "Keller", isActive: true, etag: '"l2"' },
];
const reasons = [
  { id: EINKAUF, name: "Einkauf", isActive: true, fixedKind: "purchase", etag: '"g1"' },
  { id: UMLAGERUNG, name: "Umlagerung", isActive: true, fixedKind: "transfer", etag: '"g2"' },
  { id: BRUCH, name: "Bruch", isActive: true, fixedKind: null, etag: '"g3"' },
];

interface ListFixture {
  open?: unknown[];
  items?: unknown[];
  page?: number;
  pageCount?: number;
  matchCount?: number;
}

/** The list answer for the given sections; the default is the full example. */
function listBody({ open, items, page = 1, pageCount = 1, matchCount }: ListFixture = {}) {
  const rows = items ?? [deliveryRow, transferRow, correctionRow, revertedRow];
  return {
    open: open ?? [openRow],
    finalized: {
      items: rows,
      page,
      pageSize: 50,
      pageCount,
      matchCount: matchCount ?? rows.length,
    },
  };
}

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

/** Answers the list with `body` (default: the full example) and the reference lists. */
function serve(body: unknown = listBody()) {
  fetchMock.mockImplementation((url: string) => {
    const path = url.split("?")[0] ?? url;
    if (path === "/api/stock-movements") return Promise.resolve(json(200, body));
    if (path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (path === "/api/stock-locations") return Promise.resolve(json(200, locations));
    if (path === "/api/movement-reasons") return Promise.resolve(json(200, reasons));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const listCalls = () =>
  fetchMock.mock.calls
    .map(([url]) => String(url))
    .filter((url) => url.startsWith("/api/stock-movements?") || url === "/api/stock-movements");

const headings = (table: HTMLElement) =>
  within(table)
    .getAllByRole("columnheader")
    .map((cell) => text(cell));

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Movement list (US7)", () => {
  it("shows the two sections with the open count and the finished movements", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);

    expect(await screen.findByRole("heading", { level: 1, name: "Lagerbewegungen" })).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Offen (1)" })).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Abgeschlossen" })).toBeTruthy();
  });

  it("leaves out the open section when there are no drafts", async () => {
    serve(listBody({ open: [] }));
    renderAt("/start/lagerbewegungen", user);

    await screen.findByRole("heading", { level: 2, name: "Abgeschlossen" });
    expect(screen.queryByRole("heading", { name: /^Offen/ })).toBeNull();
  });

  it("has the open columns with who started and who changed the draft", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });
    const [open, finished] = screen.getAllByRole("table");

    expect(headings(open!)).toEqual([
      "Nr.",
      "Datum",
      "Art",
      "Von",
      "Nach",
      "Grund",
      "Menge",
      "Begonnen von",
      "Zuletzt geändert von",
    ]);
    expect(headings(finished!)).toEqual(["Nr.", "Datum", "Art", "Von", "Nach", "Grund", "Menge"]);
  });

  it("formats a row: number link, date, type, vendor or locations, reason and quantity", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });
    const [open, finished] = screen.getAllByRole("table");

    const draft = within(open!).getAllByRole("row")[1]!;
    expect(within(draft).getByRole("link", { name: "1042" }).getAttribute("href")).toBe(
      `/start/lagerbewegungen/${OPEN}`,
    );
    expect(text(draft)).toContain("14:30");
    expect(text(draft)).toContain("Erika Muster");
    expect(text(draft)).toContain("Max Mustermann");

    const delivery = within(finished!).getAllByRole("row")[1]!;
    expect(text(delivery)).toContain("01.03.2026 09:00");
    expect(text(delivery)).toContain("Lieferung");
    expect(text(delivery)).toContain("Dekowelt");
    expect(text(delivery)).toContain("Regal, Keller");
    expect(text(delivery)).toContain("Einkauf");
    expect(text(delivery)).toContain("12");

    const transfer = within(finished!).getAllByRole("row")[2]!;
    expect(text(transfer)).toContain("Umlagerung");
    expect(text(transfer)).toContain("Regal");
    expect(text(transfer)).toContain("Keller");

    const correction = within(finished!).getAllByRole("row")[3]!;
    expect(text(correction)).toContain("Korrektur");
    expect(text(correction)).toContain("—");
  });

  it("marks a reverted movement with the muted text storniert after its number", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Abgeschlossen" });
    const [, finished] = screen.getAllByRole("table");

    const row = within(finished!)
      .getAllByRole("row")
      .find((r) => text(r).startsWith("1045"))!;
    expect(within(row).getByText("storniert")).toBeTruthy();
    expect(text(within(finished!).getAllByRole("row")[1]!)).not.toContain("storniert");
  });

  it("shows the count line of the finished movements", async () => {
    serve(listBody({ matchCount: 57, pageCount: 2 }));
    renderAt("/start/lagerbewegungen", user);

    expect(await screen.findByText("57 Lagerbewegungen")).toBeTruthy();
  });

  it("pages the finished movements with the page in the address", async () => {
    serve(listBody({ pageCount: 3, matchCount: 120 }));
    const router = renderAt("/start/lagerbewegungen", user);
    await screen.findByText("120 Lagerbewegungen");

    await userEvent.click(
      within(screen.getByRole("navigation", { name: "Seitennavigation" })).getByRole("button", {
        name: "Weiter",
      }),
    );

    await waitFor(() => expect(router.state.location.search).toContain("page=2"));
    expect(listCalls().some((url) => url.includes("page=2"))).toBe(true);
  });

  it("puts the filters in the address and sends them to the list", async () => {
    serve();
    const router = renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    await userEvent.selectOptions(screen.getByLabelText("Status"), "Offen");
    await waitFor(() => expect(router.state.location.search).toContain("status=open"));
    await userEvent.selectOptions(screen.getByLabelText("Art"), "Korrektur");

    await waitFor(() => expect(router.state.location.search).toContain("type=correction"));
    expect(
      listCalls().some((url) => url.includes("status=open") && url.includes("type=correction")),
    ).toBe(true);
  });

  it("offers the vendors and reasons, deactivated ones marked", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    const vendorSelect = screen.getByLabelText("Lieferant");
    expect(
      within(vendorSelect).getByRole("option", { name: "Altlieferant (deaktiviert)" }),
    ).toBeTruthy();
    expect(
      within(screen.getByLabelText("Grund")).getByRole("option", { name: "Bruch" }),
    ).toBeTruthy();
    expect(
      within(screen.getByLabelText("Lagerort")).getByRole("option", { name: "Keller" }),
    ).toBeTruthy();
  });

  it("resets the filters with Filter zurücksetzen", async () => {
    serve();
    const router = renderAt("/start/lagerbewegungen?status=finalized&locationId=" + REGAL, user);
    await screen.findByRole("heading", { level: 2, name: "Abgeschlossen" });

    await userEvent.click(screen.getByRole("button", { name: "Filter zurücksetzen" }));

    await waitFor(() => expect(router.state.location.search).toBe(""));
  });

  it("shows the empty state with links to the three entry pages", async () => {
    serve(listBody({ open: [], items: [], matchCount: 0 }));
    renderAt("/start/lagerbewegungen", user);

    expect(await screen.findByText("Es gibt noch keine Lagerbewegungen.")).toBeTruthy();
    const main = within(screen.getByRole("main"));
    expect(main.getByRole("link", { name: "Lieferung erfassen" }).getAttribute("href")).toBe(
      "/start/lieferung",
    );
    expect(main.getByRole("link", { name: "Umlagern" }).getAttribute("href")).toBe(
      "/start/umlagern",
    );
    expect(main.getByRole("link", { name: "Korrektur" }).getAttribute("href")).toBe(
      "/start/korrektur",
    );
  });

  it("shows the no-match state with a reset when filters are set", async () => {
    serve(listBody({ open: [], items: [], matchCount: 0 }));
    renderAt("/start/lagerbewegungen?type=transfer&locationId=" + KELLER, user);

    expect(await screen.findByText("Keine Lagerbewegungen entsprechen den Filtern.")).toBeTruthy();
    // The toolbar and the empty state both reset the filters.
    expect(screen.getAllByRole("button", { name: "Filter zurücksetzen" }).length).toBeGreaterThan(
      0,
    );
  });

  it("on phones the filters sit behind a Filter button", async () => {
    setViewport(true);
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    const toggle = screen.getByRole("button", { name: "Filter" });
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    await userEvent.click(toggle);
    expect(toggle.getAttribute("aria-expanded")).toBe("true");
  });

  it("has no axe violations", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
