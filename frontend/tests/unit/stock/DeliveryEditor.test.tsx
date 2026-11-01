import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json, renderAt } from "../detailsTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Movement editor" and "Dialogs"; research R4, R9, R10, R12):
//   - `/start/lieferung`: header (Lieferant select of active vendors, Lagerorte checkboxes of active locations, at
//     least one); the lookup stays disabled with "Bitte zuerst Lieferant und Lagerort wählen." until both are chosen.
//   - lines: one count column per chosen location, "Summe", remove button "{name} entfernen"; a deactivated article
//     carries the badge "Deaktiviert" and the hint "Der Artikel ist deaktiviert."
//   - removing a location with counts asks "Lagerort entfernen?" first.
//   - an article already in the list is focused and reported: „{name}“ ist bereits in der Liste.
//   - footer "{lines} Artikel, Summe {total}"; action bar with the autosave status, "Verwerfen" (only once saved),
//     "Abschließen"; the finalize dialog summarises "{lines} Artikel, insgesamt {total} Stück, in {locations}."
//   - `?addArticle={id}` adds that article and focuses its first count; phones show the lines as cards.
// Texts are the German wording of the contract; the editor's keys are added with the editor.

const MOVEMENT = "0195f6a0-0000-7000-8000-0000000000d1";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const PAPIERHAUS = "00000000-0000-0000-0000-0000000000a2";
const ALTLAST = "00000000-0000-0000-0000-0000000000a3";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const KELLER = "00000000-0000-0000-0000-0000000000e2";
const ALTLAGER = "00000000-0000-0000-0000-0000000000e3";
const CANDLE = "0195f6a0-0000-7000-8000-0000000000a1";
const PAPER = "0195f6a0-0000-7000-8000-0000000000a2";
const OLD = "0195f6a0-0000-7000-8000-0000000000a4";
const LINE_CANDLE = "0195f6a0-0000-7000-8000-0000000000f1";
const LINE_PAPER = "0195f6a0-0000-7000-8000-0000000000f2";
const EAN = "4006381333931";

const stamp = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };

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
    id: PAPIERHAUS,
    name: "Papierhaus",
    calculationFactor: 2,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v2"',
  },
  {
    id: ALTLAST,
    name: "Altlast",
    calculationFactor: 1.5,
    isActive: false,
    activeArticleCount: 0,
    etag: '"v3"',
  },
];
const locations = [
  { id: REGAL, name: "Regal", isActive: true, etag: '"l1"' },
  { id: KELLER, name: "Keller", isActive: true, etag: '"l2"' },
  { id: ALTLAGER, name: "Altlager", isActive: false, etag: '"l3"' },
];

const articleRef = (id: string, name: string, isActive = true) => ({
  id,
  articleNumber: id === CANDLE ? 1043 : 1044,
  name,
  isActive,
});
const line = (id: string, article: ReturnType<typeof articleRef>, counts: [string, number][]) => ({
  id,
  article,
  articleName: article.name,
  counts: counts.map(([locationId, quantity]) => ({ locationId, quantity })),
  available: null,
});
const draftOf = (lines: unknown[], locationIds = [REGAL, KELLER]) => ({
  id: MOVEMENT,
  number: 1042,
  type: "delivery",
  status: "draft",
  reason: { id: "00000000-0000-7000-8000-000000000001", name: "Einkauf", fixedKind: "purchase" },
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  locations: locationIds.map((id) => ({
    id,
    name: id === REGAL ? "Regal" : "Keller",
    isActive: true,
  })),
  lines,
  created: { at: stamp.at, by: stamp.by },
  lastChanged: { at: stamp.at, by: stamp.by },
  etag: '"d1"',
});

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

/** Fake server: the fixed lists, a movement (`draft`) and the lookup answer `lookup` for every query. */
function serve(
  options: {
    draft?: ReturnType<typeof draftOf>;
    lookup?: unknown;
    article?: unknown;
  } = {},
) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(json(200, locations));
    if (method === "GET" && path === "/api/stock-movements/open-count")
      return Promise.resolve(json(200, { count: 0 }));
    if (method === "GET" && path === "/api/articles/lookup")
      return Promise.resolve(
        json(200, options.lookup ?? { kind: "text", matches: [], matchCount: 0 }),
      );
    if (method === "GET" && path.startsWith("/api/articles/"))
      return Promise.resolve(json(200, options.article ?? {}));
    if (method === "GET" && path === `/api/stock-movements/${MOVEMENT}` && options.draft)
      return Promise.resolve(json(200, options.draft, { ETag: '"d1"' }));
    if (method === "POST" && path === "/api/stock-movements")
      return Promise.resolve(
        json(201, draftOf([]), { ETag: '"d1"', Location: `/api/stock-movements/${MOVEMENT}` }),
      );
    if (method === "PUT" && path === `/api/stock-movements/${MOVEMENT}`)
      return Promise.resolve(json(200, options.draft ?? draftOf([]), { ETag: '"d2"' }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const headerVendor = () => screen.getByRole("combobox", { name: "Lieferant" });
const lookupField = () =>
  screen.getByRole("textbox", { name: "Artikel suchen (EAN, Artikelnummer oder Name)" });

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Delivery editor (US2)", () => {
  it("the header offers active vendors and locations; the lookup waits until both are chosen", async () => {
    serve();
    renderAt("/start/lieferung", user);

    await waitFor(() =>
      expect(
        within(headerVendor())
          .getAllByRole("option")
          .map((o) => o.textContent),
      ).toContain("Dekowelt"),
    );
    const options = within(headerVendor())
      .getAllByRole("option")
      .map((o) => o.textContent);
    expect(options).not.toContain("Altlast");
    expect(screen.getByRole("checkbox", { name: "Regal" })).toBeTruthy();
    expect(screen.queryByRole("checkbox", { name: "Altlager" })).toBeNull();

    expect((lookupField() as HTMLInputElement).disabled).toBe(true);
    expect(screen.getByText("Bitte zuerst Lieferant und Lagerort wählen.")).toBeTruthy();

    await userEvent.selectOptions(headerVendor(), "Dekowelt");
    await userEvent.click(screen.getByRole("checkbox", { name: "Regal" }));

    await waitFor(() => expect((lookupField() as HTMLInputElement).disabled).toBe(false));
    expect(screen.queryByText("Bitte zuerst Lieferant und Lagerort wählen.")).toBeNull();
  });

  it("lines show one count column per location, the sum, and a remove button per line", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    serve({
      draft: draftOf([
        line(LINE_CANDLE, candle, [
          [REGAL, 2.5],
          [KELLER, 1],
        ]),
      ]),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    const table = await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });
    const headers = within(table)
      .getAllByRole("columnheader")
      .map((h) => h.textContent);
    expect(headers).toEqual(expect.arrayContaining(["Regal", "Keller", "Summe"]));
    expect(
      (
        within(table).getByRole("spinbutton", {
          name: "Regal: Menge Stumpenkerze rot",
        }) as HTMLInputElement
      ).value,
    ).toBe("2,5");
    expect(within(table).getByRole("button", { name: "Stumpenkerze rot entfernen" })).toBeTruthy();
  });

  it("a deactivated article carries the badge and the hint", async () => {
    const old = articleRef(OLD, "Altware", false);
    serve({ draft: draftOf([line(LINE_PAPER, old, [[REGAL, 1]])]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    expect(await screen.findByText("Deaktiviert")).toBeTruthy();
    expect(screen.getByText("Der Artikel ist deaktiviert.")).toBeTruthy();
  });

  it("removing a location with counts asks first", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    const paper = articleRef(PAPER, "Geschenkpapier");
    serve({
      draft: draftOf([
        line(LINE_CANDLE, candle, [[KELLER, 1]]),
        line(LINE_PAPER, paper, [[KELLER, 3]]),
      ]),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    await userEvent.click(await screen.findByRole("checkbox", { name: "Keller" }));

    const dialog = await screen.findByRole("alertdialog", { name: "Lagerort entfernen?" });
    expect(dialog.textContent ?? "").toContain("Die 2 Mengen für „Keller“ werden entfernt.");
    expect(within(dialog).getByRole("button", { name: "Entfernen" })).toBeTruthy();
  });

  it("scanning an article already in the list focuses its line and says so", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    serve({
      draft: draftOf([line(LINE_CANDLE, candle, [[REGAL, 2]])]),
      lookup: {
        kind: "ean",
        match: {
          id: CANDLE,
          articleNumber: 1043,
          name: "Stumpenkerze rot",
          vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
          categoryDisplayName: "Kerzen",
          isActive: true,
          eans: [EAN],
          stockTotal: 2,
          stockAtLocation: 2,
        },
      },
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByRole("table", { name: "Artikel dieser Lagerbewegung" });

    await userEvent.type(lookupField(), `${EAN}{Enter}`);

    expect(await screen.findByText("„Stumpenkerze rot“ ist bereits in der Liste.")).toBeTruthy();
    expect(screen.getAllByRole("row", { name: /Stumpenkerze rot/ })).toHaveLength(1);
    await waitFor(() =>
      expect(document.activeElement).toBe(
        screen.getByRole("spinbutton", { name: "Regal: Menge Stumpenkerze rot" }),
      ),
    );
  });

  it("the footer counts the lines and the total", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    const paper = articleRef(PAPER, "Geschenkpapier");
    serve({
      draft: draftOf([
        line(LINE_CANDLE, candle, [
          [REGAL, 2.5],
          [KELLER, 1],
        ]),
        line(LINE_PAPER, paper, [[KELLER, 4]]),
      ]),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    expect(await screen.findByText("2 Artikel, Summe 7,5")).toBeTruthy();
  });

  it("the action bar offers Verwerfen only once the draft is saved, and Abschließen always", async () => {
    serve();
    renderAt("/start/lieferung", user);
    await waitFor(() => expect((headerVendor() as HTMLInputElement).disabled).toBe(false));

    expect(screen.getByRole("button", { name: "Abschließen" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Verwerfen" })).toBeNull();

    await userEvent.selectOptions(headerVendor(), "Dekowelt");
    await userEvent.click(screen.getByRole("checkbox", { name: "Regal" }));

    expect(await screen.findByText("Gespeichert", {}, { timeout: 3000 })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Verwerfen" })).toBeTruthy();
  });

  it("the finalize dialog summarises the delivery", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    const paper = articleRef(PAPER, "Geschenkpapier");
    serve({
      draft: draftOf([
        line(LINE_CANDLE, candle, [
          [REGAL, 2.5],
          [KELLER, 1],
        ]),
        line(LINE_PAPER, paper, [[KELLER, 4]]),
      ]),
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);
    await screen.findByText("2 Artikel, Summe 7,5");

    await userEvent.click(screen.getByRole("button", { name: "Abschließen" }));

    const dialog = await screen.findByRole("alertdialog", { name: "Lieferung abschließen?" });
    expect(dialog.textContent ?? "").toContain("2 Artikel, insgesamt 7,5 Stück, in Regal, Keller.");
    expect(dialog.textContent ?? "").toContain(
      "Danach kann die Lagerbewegung nicht mehr geändert werden.",
    );
  });

  it("?addArticle adds the article and focuses its first count", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    serve({
      draft: draftOf([line(LINE_CANDLE, candle, [[REGAL, 2]])]),
      article: {
        id: PAPER,
        articleNumber: 1044,
        name: "Geschenkpapier",
        vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
        isActive: true,
        eans: [],
        etag: '"a1"',
      },
    });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}?addArticle=${PAPER}`, user);

    const count = await screen.findByRole("spinbutton", { name: "Regal: Menge Geschenkpapier" });
    await waitFor(() => expect(document.activeElement).toBe(count));
  });

  it("on phones the lines are cards, not a table", async () => {
    const candle = articleRef(CANDLE, "Stumpenkerze rot");
    setViewport(true);
    serve({ draft: draftOf([line(LINE_CANDLE, candle, [[REGAL, 2]])]) });
    renderAt(`/start/lagerbewegungen/${MOVEMENT}`, user);

    await screen.findByText("Stumpenkerze rot");
    expect(screen.queryByRole("table", { name: "Artikel dieser Lagerbewegung" })).toBeNull();
    expect(screen.getAllByRole("listitem").length).toBeGreaterThan(0);
  });

  it("has no accessibility violations on a new delivery", async () => {
    serve();
    renderAt("/start/lieferung", user);
    await waitFor(() => expect((headerVendor() as HTMLInputElement).disabled).toBe(false));

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
