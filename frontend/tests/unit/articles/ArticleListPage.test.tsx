import { act, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { t } from "../../../src/i18n/de";
import { formatEuro } from "../../../src/sections/articles/formatEuro";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Contract (specs/004-article-management/contracts/ui-routes.md, "Artikelliste"; research R4):
//   - `/artikelverwaltung/artikel` (permission `articles.view`) renders the h1 "Artikelliste" inside the
//     real shell (routes via `renderAt`). Browser title "Artikelliste – KILIAN".
//   - The list is `GET /api/articles` with `status=active` (switch off) or `status=all` (switch on), the
//     criteria as in `articleQuery.ts`; sorted and paged by the server (50 per page).
//   - Vendor and category selects are filled from `/api/vendors` and `/api/categories`; deactivated
//     entries stay in the select, marked "(deaktiviert)".
//   - Count line: polite `role="status"`, "{match} von {total} Artikeln", "{total} Artikel" when both are
//     equal, "1 Artikel" for one. Paging moves focus to the count line and shows "Seite x von y" there.
//   - The table has the columns Name, Lieferant, Kategorie, VK brutto, Aktionen (row actions are US4).
//   - Phone (< 768 px): the quick filters sit behind the button "Filter (n)" (`aria-expanded`,
//     `aria-controls`).
//   - The search field is debounced by 300 ms; a request that is replaced is aborted.

const ROUTE = "/artikelverwaltung/artikel";
const PAGE_SIZE = 50;
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const PAPIERHAUS = "00000000-0000-0000-0000-0000000000a2";
const ALTLAST = "00000000-0000-0000-0000-0000000000a3";
const WEIHNACHTEN = "00000000-0000-0000-0000-0000000000c1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";
const KUGELN = "00000000-0000-0000-0000-0000000000c3";
const GESCHENKPAPIER = "00000000-0000-0000-0000-0000000000c4";

const account = {
  id: "00000000-0000-0000-0000-0000000000b1",
  accountNumber: 4020,
  name: "Erlöse 20 %",
  isActive: true,
};

// Altlast is deactivated: it stays in the vendor select, marked "(deaktiviert)".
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

// Weihnachten is a parent; Kugeln is a deactivated leaf; Geschenkpapier is a plain leaf.
const category = (
  id: string,
  name: string,
  options: { parent?: string; isLeaf: boolean; isActive: boolean },
) => ({
  id,
  name,
  displayName: options.parent ? `Weihnachten | ${name}` : name,
  parentId: options.parent ?? null,
  proceedsAccount: account,
  isActive: options.isActive,
  isLeaf: options.isLeaf,
  subcategoryCount: options.isLeaf ? 0 : 2,
  activeArticleCount: 0,
  etag: `"${id}"`,
});
const categories = [
  category(WEIHNACHTEN, "Weihnachten", { isLeaf: false, isActive: true }),
  category(KERZEN, "Kerzen", { parent: WEIHNACHTEN, isLeaf: true, isActive: true }),
  category(KUGELN, "Kugeln", { parent: WEIHNACHTEN, isLeaf: true, isActive: false }),
  category(GESCHENKPAPIER, "Geschenkpapier", { isLeaf: true, isActive: true }),
];

/** An article as the list returns it (`Article`, no EANs). */
interface Row {
  id: string;
  name: string;
  manufacturerNumber: string | null;
  vendor: { id: string; name: string; isActive: boolean };
  category: { id: string; displayName: string; isActive: boolean };
  buyingPrice: number;
  sellingPrice: number;
  isActive: boolean;
  stockTotal: number;
  etag: string;
}

function row(
  n: number,
  options: {
    name?: string;
    manufacturerNumber?: string | null;
    vendor?: string;
    category?: string;
    active?: boolean;
    sellingPrice?: number;
  } = {},
): Row {
  const vendorRecord = vendors.find((item) => item.id === (options.vendor ?? DEKOWELT))!;
  const categoryRecord = categories.find((item) => item.id === (options.category ?? KERZEN))!;
  return {
    id: `0195f6a0-0000-7000-8000-${String(n).padStart(12, "0")}`,
    name: options.name ?? `Artikel ${String(n).padStart(3, "0")}`,
    manufacturerNumber: options.manufacturerNumber ?? null,
    vendor: { id: vendorRecord.id, name: vendorRecord.name, isActive: vendorRecord.isActive },
    category: {
      id: categoryRecord.id,
      displayName: categoryRecord.displayName,
      isActive: categoryRecord.isActive,
    },
    buyingPrice: 3.98,
    sellingPrice: options.sellingPrice ?? 9.9,
    isActive: options.active ?? true,
    stockTotal: 0,
    etag: '"1"',
  };
}

// 120 active articles from two vendors, alternating (60 each), sorted by name in the fixture.
const ROWS = Array.from({ length: 120 }, (_, index) =>
  index % 2 === 0
    ? row(index + 1, { vendor: DEKOWELT, category: KERZEN })
    : row(index + 1, { vendor: PAPIERHAUS, category: GESCHENKPAPIER }),
);

const editor: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "articles.edit",
  ] as CurrentUser["permissions"],
};

const viewer: CurrentUser = {
  ...editor,
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};

type Handler = (params: URLSearchParams, init?: RequestInit) => Response | Promise<Response>;

/**
 * A fake `GET /api/articles`: filters by the switch (status) and the vendor, pages by 50 like the
 * server. `totalCount` defaults to the number of rows given.
 */
function listing(rows: Row[], totalCount = rows.length): Handler {
  return (params) => {
    const status = params.get("status") ?? "active";
    const vendorId = params.get("vendorId");
    const matches = rows.filter(
      (item) => (status === "all" || item.isActive) && (!vendorId || item.vendor.id === vendorId),
    );
    const pageCount = Math.max(1, Math.ceil(matches.length / PAGE_SIZE));
    const page = Math.min(Number(params.get("page") ?? 1), pageCount);
    return json(200, {
      items: matches.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE),
      page,
      pageSize: PAGE_SIZE,
      pageCount,
      matchCount: matches.length,
      totalCount,
    });
  };
}

const base = "http://localhost";
const fetchMock = vi.fn();

/** Every request to `/api/articles`, as parsed query strings, in order. */
const articleCalls = () =>
  fetchMock.mock.calls
    .map(([url]) => new URL(String(url), base))
    .filter((url) => url.pathname === "/api/articles")
    .map((url) => url.searchParams);
const lastParams = () => articleCalls().at(-1)!;

/** Default fake server: vendors and categories, and the articles answered by `handler`. */
function serve(handler: Handler = listing(ROWS)) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname, searchParams } = new URL(url, base);
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (pathname === "/api/articles") return Promise.resolve(handler(searchParams, init));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** Waits until the first page of articles is on screen (the count line; phones show cards, not a table). */
async function ready() {
  await screen.findByRole("heading", { level: 1, name: t("articles.list.title") });
  await waitFor(() => expect(countRegion().textContent).toContain("Artikel"));
}

const searchBox = () => screen.getByRole("searchbox", { name: "Artikel suchen" });
const nameField = () => screen.getByRole("textbox", { name: "Filter Name" });
const vendorSelect = () => screen.getByRole("combobox", { name: /^Filter Lieferant/ });
const categorySelect = () => screen.getByRole("combobox", { name: /^Filter Kategorie/ });
/** The price filter of the filter row: one field that opens a popover with von and bis. */
const priceField = () => screen.getByRole("button", { name: /^Filter VK/ });
const priceFrom = () => screen.getByRole("textbox", { name: "Filter VK von" });
const priceTo = () => screen.getByRole("textbox", { name: "Filter VK bis" });
const switchBox = () => screen.getByRole("switch", { name: "Deaktivierte anzeigen" });
const resetButton = () => screen.queryByRole("button", { name: "Filter zurücksetzen" });
const filterToggle = () => screen.getByRole("button", { name: /^Filter( \(\d+\))?$/ });

/** The add link in the toolbar; the sidebar has a link of the same name, which is not counted. */
const addLinks = () =>
  screen
    .queryAllByRole("link", { name: "Neuer Artikel" })
    .filter((link) => !link.closest("aside, [role='complementary']"));

/** The polite count line: the status region that carries the article count. */
const countRegion = () =>
  screen.getAllByRole("status").find((region) => /Artikel/.test(region.textContent ?? ""))!;

const bodyRows = () => within(screen.getByRole("table")).getAllByRole("row").slice(2);

/** Fails unless every element comes after the previous one in the document. */
function expectInOrder(elements: HTMLElement[]) {
  for (let index = 1; index < elements.length; index++) {
    const following = elements[index - 1]!.compareDocumentPosition(elements[index]!);
    expect(following & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  }
}

describe("Article list page (US3)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  describe("price filter (feature 008)", () => {
    it("is one field that shows the column name while empty and opens a popover with von and bis", async () => {
      renderAt(ROUTE, editor);
      await ready();

      expect(priceField().textContent).toBe("VK");
      expect(screen.queryByRole("dialog")).toBeNull();
      await userEvent.click(priceField());
      expect(screen.getByRole("dialog", { name: "Filter VK" })).toBeTruthy();
      expect(priceFrom()).toBeTruthy();
      expect(priceTo()).toBeTruthy();
    });

    it("shows the range in the field, writes it to the address and asks the server", async () => {
      const router = renderAt(ROUTE, editor);
      await ready();

      await userEvent.click(priceField());
      await userEvent.type(priceFrom(), "5");
      await userEvent.type(priceTo(), "20,5");
      expect(priceField().textContent).toBe("5 – 20,5");

      await waitFor(() => expect(lastParams().get("sellingPriceFrom")).toBe("5"));
      expect(lastParams().get("sellingPriceTo")).toBe("20.5");
      expect(router.state.location.search).toContain("sellingPriceFrom=5");
    });

    it("shows a range from the address in the closed field", async () => {
      renderAt(`${ROUTE}?sellingPriceFrom=5&sellingPriceTo=20`, editor);
      await ready();

      expect(priceField().textContent).toBe("5 – 20");
    });

    it("filters a range typed the wrong way round and puts it in order when the popover closes", async () => {
      const router = renderAt(ROUTE, editor);
      await ready();

      await userEvent.click(priceField());
      await userEvent.type(priceFrom(), "30");
      await userEvent.type(priceTo(), "10");

      await waitFor(() => expect(lastParams().get("sellingPriceFrom")).toBe("10"));
      expect(lastParams().get("sellingPriceTo")).toBe("30");
      expect(router.state.location.search).toContain("sellingPriceFrom=10");
      expect(router.state.location.search).toContain("sellingPriceTo=30");

      await userEvent.keyboard("{Escape}");
      expect(priceField().textContent).toBe("10 – 30");
    });

    it("counts a set price range as one filter and is reset with the other filters", async () => {
      renderAt(`${ROUTE}?sellingPriceFrom=5`, editor);
      await ready();
      expect(priceField().textContent).toBe("ab 5");

      await userEvent.click(resetButton()!);
      await waitFor(() => expect(priceField().textContent).toBe("VK"));
    });
  });

  describe("toolbar", () => {
    it("shows the heading and the toolbar controls, then the column filters, in the contract order", async () => {
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(document.title).toBe("Artikelliste – KILIAN"));

      expectInOrder([
        searchBox(),
        switchBox(),
        addLinks()[0]!,
        nameField(),
        vendorSelect(),
        categorySelect(),
        priceField(),
      ]);
      expect(addLinks()).toHaveLength(1);
    });

    it("offers the add link to the form only with articles.edit", async () => {
      renderAt(ROUTE, viewer);
      await ready();
      expect(addLinks()).toHaveLength(0);
    });

    it("links the add button to the new-article form", async () => {
      renderAt(ROUTE, editor);
      await ready();
      expect(addLinks()[0]!.getAttribute("href")).toBe("/artikelverwaltung/artikel/neu");
    });

    it("hides the reset button until a criterion is set", async () => {
      renderAt(ROUTE, editor);
      await ready();
      expect(resetButton()).toBeNull();

      await userEvent.type(nameField(), "Kerze");
      await waitFor(() => expect(resetButton()).not.toBeNull());
    });

    it("puts every column filter in a second header row, one cell per column", async () => {
      renderAt(ROUTE, editor);
      await ready();
      const rows = within(screen.getByRole("table")).getAllByRole("row");
      const filterCells = within(rows[1]!).getAllByRole("cell");
      expect(filterCells).toHaveLength(6);
      expect(within(filterCells[0]!).getByRole("textbox", { name: "Filter Name" })).toBeTruthy();
      expect(
        within(filterCells[1]!).getByRole("combobox", { name: /^Filter Lieferant/ }),
      ).toBeTruthy();
      expect(
        within(filterCells[2]!).getByRole("combobox", { name: /^Filter Kategorie/ }),
      ).toBeTruthy();
      // One field for the price range; the two inputs appear in its popover.
      expect(within(filterCells[3]!).getByRole("button", { name: /^Filter VK/ })).toBeTruthy();
      expect(within(filterCells[3]!).queryByRole("textbox")).toBeNull();
      expect(
        within(filterCells[4]!).getByRole("combobox", { name: /^Filter Bestand/ }),
      ).toBeTruthy();
      expect(filterCells[5]!.children).toHaveLength(0);
    });

    it("keeps the filters and the reset button in place when nothing matches", async () => {
      serve(listing([row(1, { vendor: DEKOWELT })], 1));
      renderAt(`${ROUTE}?vendorId=${PAPIERHAUS}`, editor);
      await screen.findByText("Keine Artikel entsprechen den Filtern.");
      expect(vendorSelect()).toBeTruthy();
      // One reset button, the one in the toolbar (not inside the result area).
      const resets = screen.getAllByRole("button", { name: "Filter zurücksetzen" });
      expect(resets).toHaveLength(1);
      expect(resets[0]!.closest("table")).toBeNull();
      expect(resets[0]!.nextElementSibling ?? resets[0]!.parentElement).toBeTruthy();
    });

    it("keeps the switch off by default", async () => {
      renderAt(ROUTE, editor);
      await ready();
      expect(switchBox().getAttribute("aria-checked")).toBe("false");
      expect(lastParams().get("status")).toBe("active");
    });
  });

  describe("search and quick filters", () => {
    it("debounces the search by 300 ms and aborts the request it replaces", async () => {
      vi.useFakeTimers({ shouldAdvanceTime: true });
      try {
        // Requests with `q` never answer, so the first one is still in flight when the second starts.
        serve((params, init) => {
          if (!params.has("q")) return listing(ROWS)(params);
          return new Promise<Response>(() => {
            void init;
          });
        });
        renderAt(ROUTE, editor);
        const search = await screen.findByRole("searchbox", { name: "Artikel suchen" });
        const searches = () => articleCalls().filter((params) => params.has("q"));
        const signalOf = (index: number) =>
          (
            fetchMock.mock.calls.filter(([url]) =>
              new URL(String(url), base).searchParams.has("q"),
            )[index]![1] as RequestInit
          ).signal;

        await userEvent.type(search, "Kerzen");
        expect(searches()).toHaveLength(0);
        await act(() => vi.advanceTimersByTimeAsync(300));
        await waitFor(() => expect(searches()).toHaveLength(1));
        expect(searches()[0]!.get("q")).toBe("Kerzen");

        await userEvent.type(search, "x");
        await act(() => vi.advanceTimersByTimeAsync(300));
        await waitFor(() => expect(searches()).toHaveLength(2));
        expect(signalOf(0)?.aborted).toBe(true);
      } finally {
        vi.useRealTimers();
      }
    });

    it("lists every vendor, marking deactivated ones", async () => {
      renderAt(ROUTE, editor);
      await ready();
      const options = await optionTextsOf(vendorSelect());
      expect(options[0]).toBe("Alle Lieferanten");
      expect(options.slice(1).sort()).toEqual(["Altlast (deaktiviert)", "Dekowelt", "Papierhaus"]);
    });

    it("lists every category including parents, marking deactivated ones", async () => {
      renderAt(ROUTE, editor);
      await ready();
      const options = await optionTextsOf(categorySelect());
      expect(options[0]).toBe("Alle Kategorien");
      expect(options.slice(1).sort()).toEqual([
        "Geschenkpapier",
        "Weihnachten",
        "Weihnachten | Kerzen",
        "Weihnachten | Kugeln (deaktiviert)",
      ]);
    });

    it("sends the vendor choice and updates the list", async () => {
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(async () => expect(await optionTextsOf(vendorSelect())).toContain("Dekowelt"));
      await chooseOption(vendorSelect(), "Dekowelt");
      await waitFor(() => expect(lastParams().get("vendorId")).toBe(DEKOWELT));
    });

    it("the switch sends status=all and shows deactivated articles", async () => {
      serve(listing([row(500, { name: "Altartikel", active: false }), ...ROWS]));
      renderAt(ROUTE, editor);
      await ready();
      await userEvent.click(switchBox());
      expect(switchBox().getAttribute("aria-checked")).toBe("true");
      await waitFor(() => expect(lastParams().get("status")).toBe("all"));
      await screen.findByRole("link", { name: "Altartikel" });
    });
  });

  describe("count line", () => {
    it("shows the match and the total count", async () => {
      serve(
        listing(
          Array.from({ length: 38 }, (_, index) => row(index + 1)),
          120,
        ),
      );
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(countRegion().textContent).toContain("38 von 120 Artikeln"));
    });

    it("shows one total when everything matches", async () => {
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(countRegion().textContent).toContain("120 Artikel"));
      expect(countRegion().textContent).not.toMatch(/von \d+ Artikeln/);
    });

    it("uses the singular for one article", async () => {
      serve(listing([row(1)]));
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(countRegion().textContent).toMatch(/\b1 Artikel\b/));
      expect(countRegion().textContent).not.toContain("Artikeln");
    });

    it("announces the count in a polite status region", async () => {
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(countRegion().textContent).toContain("120 Artikel"));
      expect(["polite", null]).toContain(countRegion().getAttribute("aria-live"));
    });
  });

  describe("table", () => {
    it("shows the columns in order", async () => {
      renderAt(ROUTE, editor);
      await ready();
      const headers = within(screen.getByRole("table"))
        .getAllByRole("columnheader")
        .map((header) => text(header));
      expect(headers).toEqual([
        "Name",
        "Lieferant",
        "Kategorie",
        "VK brutto",
        "Bestand",
        "Aktionen",
      ]);
    });

    it("shows the manufacturer number as the second line of the vendor cell, nothing when there is none, and no article number", async () => {
      serve(
        listing([
          row(1, { name: "Stumpenkerze rot", manufacturerNumber: "HK-1042" }),
          row(2, { name: "Ohne Nummer" }),
        ]),
      );
      renderAt(ROUTE, editor);
      await ready();

      const cells = bodyRows().map((item) => within(item).getAllByRole("cell"));
      expect(text(cells[0]![0]!)).toBe("Stumpenkerze rot");
      expect(text(cells[0]![1]!)).toContain("Hersteller-Nr. HK-1042");
      expect(text(cells[1]![1]!)).not.toContain("Hersteller-Nr.");
      expect(text(cells[1]![1]!)).not.toContain("—");
      expect(within(screen.getByRole("table")).queryByText("1000")).toBeNull();
    });

    it("shows the name link, the price and the suffixes of deactivated references", async () => {
      serve(
        listing([
          row(1, { name: "Stumpenkerze rot", sellingPrice: 9.9 }),
          row(2, { name: "Altartikel", active: false, vendor: ALTLAST, category: KUGELN }),
        ]),
      );
      renderAt(`${ROUTE}?inactive=1`, editor);
      await ready();

      const cells = bodyRows().map((item) => within(item).getAllByRole("cell"));
      const first = cells[0]!;
      const second = cells[1]!;
      const link = within(bodyRows()[0]!).getByRole("link", { name: "Stumpenkerze rot" });
      expect(link.getAttribute("href")).toBe(`${ROUTE}/${row(1).id}`);

      expect(text(first[1]!)).toBe("Dekowelt");
      expect(text(first[2]!)).toBe("Weihnachten | Kerzen");
      expect(text(first[3]!)).toBe(formatEuro(9.9).replace(/\s+/g, " "));

      expect(text(second[0]!)).toContain("Altartikel");
      expect(text(second[0]!)).toContain("Deaktiviert");
      expect(text(second[1]!)).toMatch(/^Altlast\s?\(deaktiviert\)$/);
      expect(text(second[2]!)).toMatch(/^Weihnachten \| Kugeln\s?\(deaktiviert\)$/);
    });
  });

  describe("states", () => {
    it("shows the loading text while the first page is on its way", async () => {
      fetchMock.mockImplementation((url: string) => {
        const { pathname } = new URL(String(url), base);
        if (pathname === "/api/articles") return new Promise<Response>(() => {});
        if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
        if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
        return Promise.resolve(new Response(null, { status: 404 }));
      });
      renderAt(ROUTE, editor);
      expect(await screen.findByText(t("loading"))).toBeTruthy();
    });

    it("offers a retry after an error and repeats the request", async () => {
      let attempts = 0;
      serve((params) => {
        attempts += 1;
        return attempts === 1 ? new Response(null, { status: 500 }) : listing(ROWS)(params);
      });
      renderAt(ROUTE, editor);
      const retry = await screen.findByRole("button", { name: "Erneut versuchen" });
      await userEvent.click(retry);
      await waitFor(() => expect(countRegion().textContent).toContain("120 Artikel"));
      expect(attempts).toBe(2);
    });

    it("keeps the search, the switch, the quick filters and the reset in the error state", async () => {
      serve(() => new Response(null, { status: 500 }));
      renderAt(`${ROUTE}?vendorId=${PAPIERHAUS}`, editor);
      await screen.findByRole("button", { name: "Erneut versuchen" });
      expect(searchBox()).toBeTruthy();
      expect(switchBox()).toBeTruthy();
      expect(vendorSelect().textContent).toContain("Papierhaus");
      expect(categorySelect()).toBeTruthy();
      expect(resetButton()).not.toBeNull();
    });

    it("explains an empty article list and links to the form for Users with articles.edit", async () => {
      serve(listing([], 0));
      renderAt(ROUTE, editor);
      await screen.findByText("Es gibt noch keine Artikel.");
      const link = screen.getByRole("link", { name: "Neuen Artikel anlegen" });
      expect(link.getAttribute("href")).toBe("/artikelverwaltung/artikel/neu");
    });

    it("hides the link in the empty state without articles.edit", async () => {
      serve(listing([], 0));
      renderAt(ROUTE, viewer);
      await screen.findByText("Es gibt noch keine Artikel.");
      expect(screen.queryByRole("link", { name: "Neuen Artikel anlegen" })).toBeNull();
    });

    it("explains no matches and resets the filters from there", async () => {
      serve(listing([row(1, { vendor: DEKOWELT })], 1));
      renderAt(`${ROUTE}?vendorId=${PAPIERHAUS}`, editor);
      await screen.findByText("Keine Artikel entsprechen den Filtern.");
      await userEvent.click(screen.getByRole("button", { name: "Filter zurücksetzen" }));
      await waitFor(() => expect(lastParams().has("vendorId")).toBe(false));
      await waitFor(() =>
        expect(screen.queryByText("Keine Artikel entsprechen den Filtern.")).toBeNull(),
      );
    });

    it("explains that only deactivated articles match and offers the switch", async () => {
      serve(listing([row(1, { active: false, name: "Altartikel" }), row(2, { active: false })], 2));
      renderAt(ROUTE, editor);
      await screen.findByText("Nur deaktivierte Artikel entsprechen den Filtern.");
      await userEvent.click(screen.getByRole("button", { name: "Deaktivierte anzeigen" }));
      await screen.findByRole("link", { name: "Altartikel" });
      expect(switchBox().getAttribute("aria-checked")).toBe("true");
    });
  });

  describe("address", () => {
    it("writes filter changes into the address with replace", async () => {
      const router = renderAt(ROUTE, editor);
      await ready();
      await waitFor(async () => expect(await optionTextsOf(vendorSelect())).toContain("Dekowelt"));
      await chooseOption(vendorSelect(), "Dekowelt");
      await waitFor(() => expect(router.state.location.search).toContain(`vendorId=${DEKOWELT}`));
      expect(router.state.historyAction).toBe("REPLACE");
    });

    it("restores the criteria and the page from the address on mount", async () => {
      serve(listing(ROWS));
      renderAt(
        `${ROUTE}?vendorId=${DEKOWELT}&name=Kerze&inactive=1&sellingPriceFrom=5&page=2`,
        editor,
      );
      await ready();
      await waitFor(() => expect(lastParams().get("page")).toBe("2"));

      expect(lastParams().get("status")).toBe("all");
      expect(lastParams().get("vendorId")).toBe(DEKOWELT);
      expect(lastParams().get("name")).toBe("Kerze");
      expect(lastParams().get("sellingPriceFrom")).toBe("5");
      expect(vendorSelect().textContent).toBe("Dekowelt");
      expect((nameField() as HTMLInputElement).value).toBe("Kerze");
      expect(switchBox().getAttribute("aria-checked")).toBe("true");
    });
  });

  describe("paging", () => {
    it("moves to the next page, shows Seite x von y and moves the focus to the count line", async () => {
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(countRegion().textContent).toContain("Seite 1 von 3"));
      expect(bodyRows()).toHaveLength(50);

      const pagination = screen.getByRole("navigation", { name: "Seitennavigation" });
      await userEvent.click(within(pagination).getByRole("button", { name: "Weiter" }));

      await waitFor(() => expect(lastParams().get("page")).toBe("2"));
      await waitFor(() => expect(countRegion().textContent).toContain("Seite 2 von 3"));
      expect(bodyRows()).toHaveLength(50);
      expect(document.activeElement).toBe(countRegion());
    });
  });

  describe("phone", () => {
    it("puts the quick filters behind a Filter disclosure with the number of set filters", async () => {
      setViewport(true);
      renderAt(`${ROUTE}?vendorId=${DEKOWELT}&name=Stumpen`, viewer);
      await ready();

      const toggle = filterToggle();
      expect(toggle.textContent).toBe("Filter (2)");
      expect(toggle.getAttribute("aria-expanded")).toBe("false");
      const controls = toggle.getAttribute("aria-controls");
      expect(controls).toBeTruthy();
      expect(document.getElementById(controls!)).not.toBeNull();

      await userEvent.click(toggle);
      expect(toggle.getAttribute("aria-expanded")).toBe("true");
      const panel = document.getElementById(controls!)!;
      expect(within(panel).getByRole("combobox", { name: /^Lieferant/ })).toBeTruthy();
    });

    it("has no Filter disclosure on the desktop", async () => {
      renderAt(ROUTE, editor);
      await ready();
      expect(screen.queryByRole("button", { name: /^Filter( \(\d+\))?$/ })).toBeNull();
    });
  });

  describe("accessibility", () => {
    it("has no axe violations on the desktop", async () => {
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(countRegion().textContent).toContain("Seite 1 von 3"));
      expect((await axe(document.body)).violations).toEqual([]);
    });

    it("has no axe violations on the phone", async () => {
      setViewport(true);
      renderAt(ROUTE, editor);
      await ready();
      await waitFor(() => expect(countRegion().textContent).toContain("Seite 1 von 3"));
      expect((await axe(document.body)).violations).toEqual([]);
    });
  });
});
