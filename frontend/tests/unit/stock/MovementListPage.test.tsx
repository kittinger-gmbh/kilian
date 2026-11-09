import { cleanup, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Lagerbewegungen"; tasks T084):
//   - h1 "Lagerbewegungen"; no status filter ("Offen" and "Abgeschlossen" are separate sections, the filters apply to
//     both, the page never sends `status`); "Filter zurücksetzen" in the toolbar (with or without results), the filters Art, Von, Nach, Grund stand in a filter row over their columns (one colgroup with the
//     tables). Von is one searchable select with the groups Lagerorte and Lieferanten, Nach lists the Lagerorte; the address keeps `from=location:<id>`,
//     `from=vendor:<id>` and `to=<id>`.
//   - h2 "Offen ({n})" (left out when empty), then h2 "Abgeschlossen", each a table with the same columns, without a number:
//     Erstellt / Abgeschlossen (dd.MM.yyyy HH:mm, a link to the movement), Art, Von, Nach, Grund, Menge, Aktionen (edit button for drafts, view
//     button for finalized movements, both links to the details page).
//   - reverted rows show the muted text "storniert" after the date.
//   - "Abgeschlossen" has the count line "{n} Lagerbewegungen" and pagination.
//   - empty: "Es gibt noch keine Lagerbewegungen." with links to the three entry pages;
//     no matches: "Keine Lagerbewegungen entsprechen den Filtern." (the filters and the reset stay where they are).
//   - the filters live in the address; the list reads them from there.

const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const ALTLIEFERANT = "00000000-0000-0000-0000-0000000000a2";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const EINKAUF = "00000000-0000-7000-8000-000000000001";
const UMLAGERUNG = "00000000-0000-7000-8000-000000000002";
const BRUCH = "00000000-0000-0000-0000-0000000000b1";
const INVENTUR = "00000000-0000-0000-0000-0000000000c1";
const BOOKING = "0195f6a0-0000-7000-8000-0000000000a7";

const OPEN = "0195f6a0-0000-7000-8000-0000000000a1";
const DELIVERY = "0195f6a0-0000-7000-8000-0000000000a2";
const TRANSFER = "0195f6a0-0000-7000-8000-0000000000a3";
const CORRECTION = "0195f6a0-0000-7000-8000-0000000000a4";
const REVERTED = "0195f6a0-0000-7000-8000-0000000000a5";
const STORNO = "0195f6a0-0000-7000-8000-0000000000a6";

const openRow = {
  id: OPEN,
  type: "delivery",
  status: "draft",
  createdAt: at(2, 14, 30),
  date: at(2, 14, 30),
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  sources: [],
  destinations: [{ id: REGAL, name: "Regal", isActive: true }],
  totalQuantity: 2,
  etag: '"o1"',
};

const deliveryRow = {
  id: DELIVERY,
  type: "delivery",
  status: "finalized",
  createdAt: at(1, 8, 30),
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
  type: "transfer",
  status: "finalized",
  createdAt: at(3, 8, 0),
  date: at(3, 8, 15),
  reason: { id: UMLAGERUNG, name: "Umlagerung", fixedKind: "transfer" },
  sources: [{ id: REGAL, name: "Regal", isActive: true }],
  destinations: [{ id: KELLER, name: "Keller", isActive: true }],
  totalQuantity: 3,
  etag: '"t1"',
};

const correctionRow = {
  id: CORRECTION,
  type: "correction",
  status: "finalized",
  createdAt: at(4, 10, 0),
  date: at(4, 10, 5),
  reason: { id: BRUCH, name: "Bruch", fixedKind: null },
  sources: [{ id: REGAL, name: "Regal", isActive: true }],
  destinations: [],
  totalQuantity: 1,
  etag: '"c1"',
};

const revertedRow = {
  id: REVERTED,
  type: "delivery",
  status: "finalized",
  createdAt: at(5, 10, 30),
  date: at(5, 11, 0),
  reason: { id: EINKAUF, name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: ALTLIEFERANT, name: "Altlieferant", isActive: false },
  sources: [],
  destinations: [{ id: REGAL, name: "Regal", isActive: true }],
  totalQuantity: 4,
  revertedBy: { id: STORNO, type: "correction", status: "draft", createdAt: at(6, 9, 0) },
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

/** A filter of the filter row ("Filter {name}"). */
const filter = (name: string) =>
  screen.getByRole("combobox", { name: new RegExp(`^(Filter )?${name}`) });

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

  it("has the same columns in both tables, only the date column is named per table", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });
    const [open, finished] = screen.getAllByRole("table");

    const common = ["Art", "Von", "Nach", "Grund", "Menge", "Aktionen"];
    expect(headings(open!)).toEqual(["Erstellt", ...common]);
    expect(headings(finished!)).toEqual(["Abgeschlossen", ...common]);
    const widths = (table: HTMLElement) =>
      Array.from(table.querySelectorAll("col")).map((col) => col.className);
    expect(widths(open!)).toEqual(widths(finished!));
    expect(widths(open!)).toHaveLength(7);
  });

  it("has an edit button for a draft and a view button for a finalized movement", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });
    const [open, finished] = screen.getAllByRole("table");

    const edit = within(open!).getByRole("link", {
      name: "Lieferung vom 02.03.2026, 14:30 bearbeiten",
    });
    expect(edit.getAttribute("href")).toBe(`/start/lagerbewegungen/${OPEN}`);
    expect(within(open!).queryByRole("link", { name: /ansehen/ })).toBeNull();

    const view = within(finished!).getByRole("link", {
      name: "Lieferung vom 01.03.2026, 08:30 ansehen",
    });
    expect(view.getAttribute("href")).toBe(`/start/lagerbewegungen/${DELIVERY}`);
    expect(within(finished!).queryByRole("link", { name: /bearbeiten/ })).toBeNull();
  });

  it("formats a row: date link, type, vendor or locations, reason and quantity", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });
    const [open, finished] = screen.getAllByRole("table");

    const draft = within(open!).getAllByRole("row")[1]!;
    // The date is a link to the movement (besides the row action); no number anywhere.
    expect(within(draft).getByRole("link", { name: "02.03.2026 14:30" }).getAttribute("href")).toBe(
      `/start/lagerbewegungen/${OPEN}`,
    );
    expect(text(draft)).not.toMatch(/10\d\d/);
    expect(text(draft)).not.toContain("Erika Muster");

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

  it("names an inventory booking Korrektur vom {effectiveAt}, not by its creation time (007)", async () => {
    // Booked on 02.01.2027 for the Stichzeitpunkt 31.12.2026 23:59:59.9999999: the entry carries the effective time.
    const booking = {
      id: BOOKING,
      type: "correction",
      status: "finalized",
      createdAt: new Date(2027, 0, 2, 10, 15).toISOString(),
      effectiveAt: new Date(2026, 11, 31, 23, 59, 59).toISOString(),
      date: new Date(2026, 11, 31, 23, 59, 59).toISOString(),
      reason: { id: INVENTUR, name: "Inventur", fixedKind: null },
      sources: [{ id: REGAL, name: "Regal", isActive: true }],
      destinations: [{ id: KELLER, name: "Keller", isActive: true }],
      totalQuantity: 5,
      inventoryRun: {
        id: "0195f6a0-0000-7000-8000-0000000000b1",
        location: { id: REGAL, name: "Regal", isActive: true },
        inventoryDate: "2026-12-31",
      },
      etag: '"b1"',
    };
    serve(listBody({ items: [booking] }));
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Abgeschlossen" });
    const [, finished] = screen.getAllByRole("table");

    const row = within(finished!).getAllByRole("row")[1]!;
    expect(text(row)).toContain("31.12.2026 23:59");
    expect(text(row)).toContain("Korrektur");
    expect(text(row)).toContain("Inventur");
    expect(
      within(row).getByRole("link", { name: "Korrektur vom 31.12.2026, 23:59 ansehen" }),
    ).toBeTruthy();
    expect(within(finished!).queryByRole("link", { name: /02\.01\.2027/ })).toBeNull();
  });

  it("marks a reverted movement with the muted text storniert after its date", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Abgeschlossen" });
    const [, finished] = screen.getAllByRole("table");

    const row = within(finished!)
      .getAllByRole("row")
      .find((r) => text(r).startsWith("05.03.2026 11:00"))!;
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

    await chooseOption(filter("Art"), "Korrektur");

    await waitFor(() => expect(router.state.location.search).toContain("type=correction"));
    expect(listCalls().some((url) => url.includes("type=correction"))).toBe(true);
  });

  it("has no status filter and never sends status, even with an old status in the address", async () => {
    serve();
    const router = renderAt("/start/lagerbewegungen?status=open", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    expect(screen.queryByRole("combobox", { name: /^Status/ })).toBeNull();
    // Both sections stay, whatever the old address says.
    expect(screen.getByRole("heading", { level: 2, name: "Abgeschlossen" })).toBeTruthy();
    expect(listCalls().every((url) => !url.includes("status"))).toBe(true);

    await chooseOption(filter("Art"), "Korrektur");
    await waitFor(() => expect(router.state.location.search).toBe("?type=correction"));
  });

  it("offers Von with locations then vendors under group headers, and Nach with the locations", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    const from = filter("Von");
    expect(await optionTextsOf(from)).toEqual([
      "Alle",
      "Regal",
      "Keller",
      "Dekowelt",
      "Altlieferant (deaktiviert)",
    ]);
    await userEvent.click(from);
    expect(
      within(screen.getByRole("group", { name: "Lagerorte" }))
        .getAllByRole("option")
        .map(text),
    ).toEqual(["Regal", "Keller"]);
    expect(
      within(screen.getByRole("group", { name: "Lieferanten" }))
        .getAllByRole("option")
        .map(text),
    ).toEqual(["Dekowelt", "Altlieferant (deaktiviert)"]);
    await userEvent.keyboard("{Escape}");

    expect(await optionTextsOf(filter("Nach"))).toEqual(["Alle", "Regal", "Keller"]);
    expect(await optionTextsOf(filter("Grund"))).toContain("Bruch");
  });

  it("puts Art, Von, Nach and Grund in a filter row over their columns", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    const filterTable = filter("Art").closest("table")!;
    const columns = filterTable.querySelectorAll("col").length;
    const [open, finished] = screen.getAllByRole("table");
    expect(open!.querySelectorAll("col")).toHaveLength(columns);
    expect(finished!.querySelectorAll("col")).toHaveLength(columns);
    const cells = Array.from(filterTable.querySelectorAll("td"));
    expect(cells).toHaveLength(columns);
    expect(cells[1]!.contains(filter("Art"))).toBe(true);
    expect(cells[2]!.contains(filter("Von"))).toBe(true);
    expect(cells[3]!.contains(filter("Nach"))).toBe(true);
    expect(cells[4]!.contains(filter("Grund"))).toBe(true);
  });

  it("keeps Von and Nach in the address and sends them to the list", async () => {
    serve();
    const router = renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    await chooseOption(filter("Von"), "Dekowelt");
    await waitFor(() => expect(router.state.location.search).toBe(`?from=vendor%3A${DEKOWELT}`));
    expect(listCalls().some((url) => url.includes(`fromVendorId=${DEKOWELT}`))).toBe(true);

    await chooseOption(filter("Von"), "Regal");
    await chooseOption(filter("Nach"), "Keller");
    await waitFor(() => expect(router.state.location.search).toContain(`to=${KELLER}`));
    expect(new URLSearchParams(router.state.location.search).get("from")).toBe(`location:${REGAL}`);
    expect(
      listCalls().some(
        (url) => url.includes(`fromLocationId=${REGAL}`) && url.includes(`toLocationId=${KELLER}`),
      ),
    ).toBe(true);
  });

  it("restores Von and Nach from the address and counts them as filters", async () => {
    setViewport(true);
    serve();
    renderAt(`/start/lagerbewegungen?from=vendor:${ALTLIEFERANT}&to=${KELLER}`, user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    expect(listCalls().some((url) => url.includes(`fromVendorId=${ALTLIEFERANT}`))).toBe(true);
    expect(screen.getByRole("button", { name: "Filter (2)" })).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: "Filter (2)" }));
    expect(screen.getByRole("combobox", { name: /^Von/ }).textContent).toBe(
      "Altlieferant (deaktiviert)",
    );
    expect(screen.getByRole("combobox", { name: /^Nach/ }).textContent).toBe("Keller");
  });

  it("ignores a malformed Von or Nach in the address", async () => {
    serve();
    renderAt("/start/lagerbewegungen?from=foo:bar&to=nope", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    expect(listCalls().every((url) => !url.includes("From") && !url.includes("To"))).toBe(true);
  });

  it("resets the filters with Filter zurücksetzen", async () => {
    serve();
    const router = renderAt("/start/lagerbewegungen?from=location:" + REGAL, user);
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
    renderAt("/start/lagerbewegungen?type=transfer&to=" + KELLER, user);

    expect(await screen.findByText("Keine Lagerbewegungen entsprechen den Filtern.")).toBeTruthy();
    // The filters stay, and the toolbar has the only reset button.
    expect(filter("Art")).toBeTruthy();
    expect(screen.getAllByRole("button", { name: "Filter zurücksetzen" })).toHaveLength(1);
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

  it("keeps the reset button in the toolbar while results are shown, and none without filters", async () => {
    serve();
    renderAt("/start/lagerbewegungen?type=delivery", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });
    expect(screen.getAllByRole("button", { name: "Filter zurücksetzen" })).toHaveLength(1);
    cleanup();

    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });
    expect(screen.queryByRole("button", { name: "Filter zurücksetzen" })).toBeNull();
  });

  it("has no axe violations", async () => {
    serve();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Offen (1)" });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
