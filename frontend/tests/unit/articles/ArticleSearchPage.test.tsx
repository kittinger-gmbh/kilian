import { act, fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { t } from "../../../src/i18n/de";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Contract (specs/004-article-management/contracts/ui-routes.md, "Erweiterte Suche"; openapi `listArticles`):
//   - `/artikelverwaltung/suche` (permission `articles.view`) renders the h1 "Erweiterte Suche" inside the
//     real shell. Browser title "Erweiterte Suche – KILIAN".
//   - All fields are optional: "Name enthält", "Lieferant", "Kategorie", "VK von" / "VK bis", "EK von" /
//     "EK bis", "EAN", and the radio group "Status" ("Alle", "Aktiv", "Deaktiviert"; default "Alle").
//   - "Suchen" writes the criteria and `run=1` into the address and sends `GET /api/articles` with the
//     API parameter names (`name`, `vendorId`, `categoryId`, `sellingPriceFrom`/`To`,
//     `buyingPriceFrom`/`To`, `ean`, `status`, `page`). "Alle" sends `status=all`.
//   - Enter in any field submits. "Zurücksetzen" clears the form and the results.
//   - Client validation sits at the field (`aria-invalid`, `aria-describedby`); nothing is sent then.
//   - Results under `h2` "Ergebnis"; the count is `role="status"`: "{n} Artikel gefunden" or "Kein Artikel
//     gefunden.". The table has the columns Name, Lieferant, Kategorie, EK netto, VK brutto, Status (text),
//     no row actions; pagination as the list (50 per page). Focus moves to the result heading.
//   - Mounting with a query string restores the form; the search runs only when `run=1` is present.

const ROUTE = "/artikelverwaltung/suche";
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

// Weihnachten is a parent; Kugeln is a deactivated leaf; Kerzen and Geschenkpapier are active leaves.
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

/** An article as the search returns it (`Article`, no EANs). */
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
    buyingPrice?: number;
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
    buyingPrice: options.buyingPrice ?? 3.98,
    sellingPrice: options.sellingPrice ?? 9.9,
    isActive: options.active ?? true,
    stockTotal: 0,
    etag: '"1"',
  };
}

// Stumpenkerze rot and Altkerze rot match "rot kerze"; the second one is deactivated.
const ROWS = [
  row(1, { name: "Stumpenkerze rot", vendor: DEKOWELT, category: KERZEN, buyingPrice: 3.98 }),
  row(2, {
    name: "Altkerze rot",
    vendor: DEKOWELT,
    category: KUGELN,
    buyingPrice: 4,
    active: false,
  }),
  row(3, {
    name: "Geschenkpapier rot",
    vendor: PAPIERHAUS,
    category: GESCHENKPAPIER,
    buyingPrice: 1,
    sellingPrice: 2,
  }),
  row(4, {
    name: "Stumpenkerze weiss",
    vendor: DEKOWELT,
    category: KERZEN,
    buyingPrice: 2.5,
    sellingPrice: 4.99,
  }),
];

const viewer: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};

type Handler = (params: URLSearchParams, init?: RequestInit) => Response | Promise<Response>;

const inRange = (value: number, from: string | null, to: string | null) =>
  (from === null || value >= Number(from)) && (to === null || value <= Number(to));

/**
 * A fake `GET /api/articles`: filters by the status, the name words (contained, any order), vendor,
 * category and the price ranges; pages by 50 like the server. `totalCount` defaults to the rows given.
 * The EAN is not filtered here; the tests check what is sent.
 */
function searching(rows: Row[], totalCount = rows.length): Handler {
  return (params) => {
    const status = params.get("status") ?? "active";
    const words = (params.get("name") ?? "").toLowerCase().split(/\s+/).filter(Boolean);
    const vendorId = params.get("vendorId");
    const categoryId = params.get("categoryId");
    const matches = rows.filter(
      (item) =>
        (status === "all" || (status === "active") === item.isActive) &&
        words.every((word) => item.name.toLowerCase().includes(word)) &&
        (!vendorId || item.vendor.id === vendorId) &&
        (!categoryId || item.category.id === categoryId) &&
        inRange(item.buyingPrice, params.get("buyingPriceFrom"), params.get("buyingPriceTo")) &&
        inRange(item.sellingPrice, params.get("sellingPriceFrom"), params.get("sellingPriceTo")),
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
function serve(handler: Handler = searching(ROWS)) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname, searchParams } = new URL(url, base);
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (pathname === "/api/articles") return Promise.resolve(handler(searchParams, init));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const heading = (name: string, level = 1) => screen.getByRole("heading", { level, name });
const nameField = () => screen.getByRole("textbox", { name: "Name enthält" });
const manufacturerField = () =>
  screen.getByRole("textbox", { name: t("articles.search.manufacturerNumber") });
const vendorSelect = () => screen.getByRole("combobox", { name: /^Lieferant/ });
const categorySelect = () => screen.getByRole("combobox", { name: /^Kategorie/ });
const buyingFrom = () => screen.getByRole("textbox", { name: "EK von" });
const buyingTo = () => screen.getByRole("textbox", { name: "EK bis" });
const sellingFrom = () => screen.getByRole("textbox", { name: "VK von" });
const sellingTo = () => screen.getByRole("textbox", { name: "VK bis" });
const eanField = () => screen.getByRole("textbox", { name: "EAN" });
const statusGroup = () => screen.getByRole("radiogroup", { name: "Status" });
const statusRadio = (label: string) =>
  within(statusGroup()).getByRole("radio", { name: label }) as HTMLInputElement;
const searchButton = () => screen.getByRole("button", { name: "Suchen" });
const resetButton = () => screen.getByRole("button", { name: "Zurücksetzen" });

/** The polite count line of the result: the status region that says "gefunden". */
const countRegion = () =>
  screen.queryAllByRole("status").find((region) => /gefunden/.test(region.textContent ?? ""));

const resultHeading = () => screen.queryByRole("heading", { level: 2, name: "Ergebnis" });
const resultTable = () => screen.queryByRole("table");
const bodyRows = () => within(resultTable()!).getAllByRole("row").slice(1);

/** Fills the form like a person would and submits with the button. */
async function search(
  fields: Partial<
    Record<"name" | "buyingFrom" | "buyingTo" | "sellingFrom" | "sellingTo" | "ean", string>
  >,
) {
  const entries: [keyof typeof fields, () => HTMLElement][] = [
    ["name", nameField],
    ["buyingFrom", buyingFrom],
    ["buyingTo", buyingTo],
    ["sellingFrom", sellingFrom],
    ["sellingTo", sellingTo],
    ["ean", eanField],
  ];
  for (const [key, field] of entries) {
    if (fields[key] !== undefined) {
      await userEvent.type(field(), fields[key]);
    }
  }
  await userEvent.click(searchButton());
}

/** The text of everything the field points to with aria-describedby (hints and messages). */
function describedText(field: HTMLElement) {
  return (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id))
    .map((element) => (element ? text(element) : ""))
    .join(" ");
}

/** The query string of the address the router shows. */
function address(router: { state: { location: { search: string } } }) {
  return new URLSearchParams(router.state.location.search);
}

/** Waits until the result heading has taken focus (the search finished and the answer is shown). */
async function expectResultFocused() {
  await waitFor(() => expect(document.activeElement).toBe(resultHeading()));
}

describe("Advanced article search (US5)", () => {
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

  describe("sorting (feature 008)", () => {
    it("shows no sort buttons and sends no sort", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      await search({ name: "kerze" });
      await waitFor(() => expect(resultTable()).toBeTruthy());

      expect(screen.queryAllByRole("button", { name: /sortier/i })).toHaveLength(0);
      expect(lastParams().has("sort")).toBe(false);
      expect(lastParams().has("dir")).toBe(false);
    });
  });

  describe("form", () => {
    it("shows the heading, the title and every field with its label", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await waitFor(() => expect(document.title).toBe("Erweiterte Suche – KILIAN"));

      expect(nameField()).toBeTruthy();
      expect(vendorSelect()).toBeTruthy();
      expect(categorySelect()).toBeTruthy();
      expect(sellingFrom()).toBeTruthy();
      expect(sellingTo()).toBeTruthy();
      expect(buyingFrom()).toBeTruthy();
      expect(buyingTo()).toBeTruthy();
      expect(eanField()).toBeTruthy();
      expect(searchButton()).toBeTruthy();
      expect(resetButton()).toBeTruthy();
    });

    it("explains the name and the EAN field in hints", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      expect(describedText(nameField())).toContain(
        "Alle Wörter müssen vorkommen, in beliebiger Reihenfolge.",
      );
      expect(describedText(eanField())).toContain(
        "? steht für eine unbekannte Ziffer, z. B. 400638?33393?",
      );
    });

    it("lists every vendor and category, marking deactivated ones", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await waitFor(async () =>
        expect(await optionTextsOf(vendorSelect())).toContain("Altlast (deaktiviert)"),
      );

      const vendorOptions = await optionTextsOf(vendorSelect());
      expect(vendorOptions[0]).toBe("Alle Lieferanten");
      expect(vendorOptions.slice(1).sort()).toEqual([
        "Altlast (deaktiviert)",
        "Dekowelt",
        "Papierhaus",
      ]);

      const categoryOptions = await optionTextsOf(categorySelect());
      expect(categoryOptions[0]).toBe("Alle Kategorien");
      expect(categoryOptions.slice(1).sort()).toEqual([
        "Geschenkpapier",
        "Weihnachten",
        "Weihnachten | Kerzen",
        "Weihnachten | Kugeln (deaktiviert)",
      ]);
    });

    it("offers the status as a radio group with Alle selected by default", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      expect(statusRadio("Alle").checked).toBe(true);
      expect(statusRadio("Aktiv").checked).toBe(false);
      expect(statusRadio("Deaktiviert").checked).toBe(false);
    });

    it("does not search before the first submit", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      expect(searchButton()).toBeTruthy();
      await act(() => new Promise((resolve) => setTimeout(resolve, 50)));

      expect(articleCalls()).toHaveLength(0);
      expect(resultHeading()).toBeNull();
    });
  });

  describe("search", () => {
    it("sends the criteria, writes them and run=1 into the address, and shows the result", async () => {
      const router = renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      await search({ name: "rot kerze" });

      await waitFor(() => expect(lastParams().get("name")).toBe("rot kerze"));
      expect(lastParams().get("status")).toBe("all");
      await waitFor(() => expect(address(router).get("run")).toBe("1"));
      expect(address(router).get("name")).toBe("rot kerze");

      await expectResultFocused();
      await waitFor(() => expect(countRegion()?.textContent).toContain("2 Artikel gefunden"));
      expect(screen.getByRole("link", { name: "Stumpenkerze rot" })).toBeTruthy();
      expect(screen.getByRole("link", { name: "Altkerze rot" })).toBeTruthy();
      expect(screen.queryByRole("link", { name: "Geschenkpapier rot" })).toBeNull();
    });

    it("shows the result columns in order, the status as text and no row actions", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await search({ name: "rot kerze" });
      await waitFor(() => expect(resultTable()).not.toBeNull());

      const headers = within(resultTable()!)
        .getAllByRole("columnheader")
        .map((header) => text(header));
      expect(headers).toEqual([
        "Name",
        "Lieferant",
        "Kategorie",
        "EK netto",
        "VK brutto",
        "Bestand",
        "Status",
      ]);

      const inactiveRow = bodyRows().find((item) => text(item).includes("Altkerze rot"))!;
      expect(text(within(inactiveRow).getAllByRole("cell").at(-1)!)).toBe("Deaktiviert");
      expect(within(resultTable()!).queryAllByRole("button")).toHaveLength(0);
    });

    it("names the result table Suchergebnis (not Artikelliste) for assistive technology", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await search({ name: "rot kerze" });
      await waitFor(() => expect(resultTable()).not.toBeNull());

      expect(screen.getByRole("table", { name: "Suchergebnis" })).toBe(resultTable());
      expect(screen.queryByRole("table", { name: "Artikelliste" })).toBeNull();
    });

    it("sends the vendor, the category, the price ranges and the EAN unchanged", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await waitFor(async () => expect(await optionTextsOf(vendorSelect())).toContain("Dekowelt"));
      await waitFor(async () =>
        expect(await optionTextsOf(categorySelect())).toContain("Weihnachten | Kerzen"),
      );

      await chooseOption(vendorSelect(), "Dekowelt");
      await chooseOption(categorySelect(), "Weihnachten | Kerzen");
      await userEvent.type(buyingFrom(), "2");
      await userEvent.type(buyingTo(), "5,5");
      await userEvent.type(sellingFrom(), "9,9");
      await userEvent.type(sellingTo(), "10");
      await userEvent.type(eanField(), "400638?33393?");
      await userEvent.click(searchButton());

      await waitFor(() => expect(lastParams().get("ean")).toBe("400638?33393?"));
      const params = lastParams();
      expect(params.get("vendorId")).toBe(DEKOWELT);
      expect(params.get("categoryId")).toBe(KERZEN);
      expect(Number(params.get("buyingPriceFrom"))).toBe(2);
      expect(Number(params.get("buyingPriceTo"))).toBe(5.5);
      expect(Number(params.get("sellingPriceFrom"))).toBe(9.9);
      expect(Number(params.get("sellingPriceTo"))).toBe(10);
    });

    it("has the field Herstellerartikelnummer after the name, with its hint, and sends it as manufacturerNumber", async () => {
      const router = renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      expect(
        nameField().compareDocumentPosition(manufacturerField()) & Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
      expect(describedText(manufacturerField())).toBe("Enthält, Groß-/Kleinschreibung egal.");

      await userEvent.type(manufacturerField(), "  hk-10 ");
      await userEvent.click(searchButton());

      await waitFor(() => expect(lastParams().get("manufacturerNumber")).toBe("hk-10"));
      await waitFor(() => expect(address(router).get("manufacturerNumber")).toBe("hk-10"));
    });

    it("refuses a manufacturer number over 50 characters at the field and sends nothing", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      fireEvent.change(manufacturerField(), { target: { value: "x".repeat(51) } });

      await userEvent.click(searchButton());

      expect(describedText(manufacturerField())).toContain(
        t("articles.error.manufacturerNumber.tooLong"),
      );
      expect(manufacturerField().getAttribute("aria-invalid")).toBe("true");
      expect(articleCalls()).toHaveLength(0);
    });

    it("reads the manufacturer number from the address into the field", async () => {
      renderAt(`${ROUTE}?manufacturerNumber=HK-9&run=1`, viewer);
      await heading("Erweiterte Suche");

      expect(manufacturerField()).toHaveProperty("value", "HK-9");
      await waitFor(() => expect(lastParams().get("manufacturerNumber")).toBe("HK-9"));
    });

    it("sends status=active and status=inactive for the radio choices", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      await userEvent.click(statusRadio("Deaktiviert"));
      await search({ name: "rot" });
      await waitFor(() => expect(lastParams().get("status")).toBe("inactive"));

      await userEvent.click(statusRadio("Aktiv"));
      await userEvent.click(searchButton());
      await waitFor(() => expect(lastParams().get("status")).toBe("active"));
    });

    it("submits with Enter in a field", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      await userEvent.type(nameField(), "rot{Enter}");

      await waitFor(() => expect(lastParams().get("name")).toBe("rot"));
      await expectResultFocused();
    });

    it("shows the empty result", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await search({ name: "Nichts" });

      await waitFor(() => expect(countRegion()?.textContent).toContain("Kein Artikel gefunden."));
      expect(resultHeading()).not.toBeNull();
    });

    it("pages the result by 50", async () => {
      serve(
        searching(
          Array.from({ length: 120 }, (_, index) => row(index + 1, { name: `Kerze ${index + 1}` })),
        ),
      );
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await search({ name: "kerze" });

      await waitFor(() => expect(countRegion()?.textContent).toContain("120 Artikel gefunden"));
      expect(bodyRows()).toHaveLength(PAGE_SIZE);
      const pagination = screen.getByRole("navigation", { name: "Seitennavigation" });
      await userEvent.click(within(pagination).getByRole("button", { name: "Weiter" }));

      await waitFor(() => expect(lastParams().get("page")).toBe("2"));
      await waitFor(() => expect(bodyRows()).toHaveLength(PAGE_SIZE));
    });
  });

  describe("validation", () => {
    it("refuses a reversed price range at the from field and sends nothing", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      await search({ buyingFrom: "5", buyingTo: "2" });

      const message = "„von“ darf nicht größer als „bis“ sein.";
      await waitFor(() => expect(text(document.body)).toContain(message));
      expect(buyingFrom().getAttribute("aria-invalid")).toBe("true");
      expect(describedText(buyingFrom())).toContain(message);
      expect(articleCalls()).toHaveLength(0);
    });

    it("refuses a selling price range reversed in the same way", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      await search({ sellingFrom: "10", sellingTo: "2" });

      await waitFor(() =>
        expect(text(document.body)).toContain("„von“ darf nicht größer als „bis“ sein."),
      );
      expect(articleCalls()).toHaveLength(0);
    });

    it("refuses an EAN with letters or more than 13 characters", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      const message = "Nur Ziffern und ? erlaubt, höchstens 13 Zeichen.";

      await search({ ean: "40063A" });
      await waitFor(() => expect(text(document.body)).toContain(message));
      expect(eanField().getAttribute("aria-invalid")).toBe("true");

      await userEvent.clear(eanField());
      await userEvent.type(eanField(), "12345678901234");
      await userEvent.click(searchButton());
      await waitFor(() => expect(text(document.body)).toContain(message));

      expect(articleCalls()).toHaveLength(0);
    });

    it("refuses more than ten words in the name", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");

      await search({ name: "eins zwei drei vier fünf sechs sieben acht neun zehn elf" });

      await waitFor(() => expect(text(document.body)).toContain("Höchstens 10 Wörter."));
      expect(nameField().getAttribute("aria-invalid")).toBe("true");
      expect(articleCalls()).toHaveLength(0);
    });
  });

  describe("reset and address", () => {
    it("Zurücksetzen clears the form and the result and removes run=1", async () => {
      const router = renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await search({ name: "rot kerze" });
      await expectResultFocused();

      await userEvent.click(statusRadio("Aktiv"));
      await userEvent.click(resetButton());

      await waitFor(() => expect((nameField() as HTMLInputElement).value).toBe(""));
      expect(statusRadio("Alle").checked).toBe(true);
      expect(resultHeading()).toBeNull();
      await waitFor(() => expect(address(router).has("run")).toBe(false));
      expect(address(router).has("name")).toBe(false);
    });

    it("mounting with a query string restores the criteria and runs the search", async () => {
      renderAt(`${ROUTE}?name=rot+kerze&status=active&run=1`, viewer);
      await heading("Erweiterte Suche");

      await waitFor(() => expect((nameField() as HTMLInputElement).value).toBe("rot kerze"));
      expect(statusRadio("Aktiv").checked).toBe(true);
      await waitFor(() => expect(lastParams().get("name")).toBe("rot kerze"));
      expect(lastParams().get("status")).toBe("active");
      await waitFor(() => expect(countRegion()?.textContent).toContain("1 Artikel gefunden"));
    });

    it("a query string without run=1 restores the form but does not search", async () => {
      renderAt(`${ROUTE}?name=rot`, viewer);
      await heading("Erweiterte Suche");

      await waitFor(() => expect((nameField() as HTMLInputElement).value).toBe("rot"));
      await act(() => new Promise((resolve) => setTimeout(resolve, 50)));
      expect(articleCalls()).toHaveLength(0);
      expect(resultHeading()).toBeNull();
    });
  });

  describe("accessibility", () => {
    it("has no axe violations on the desktop with a result", async () => {
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await search({ name: "rot kerze" });
      await waitFor(() => expect(countRegion()?.textContent).toContain("2 Artikel gefunden"));
      expect((await axe(document.body)).violations).toEqual([]);
    });

    it("has no axe violations on the phone with a result", async () => {
      setViewport(true);
      renderAt(ROUTE, viewer);
      await heading("Erweiterte Suche");
      await search({ name: "rot kerze" });
      await waitFor(() => expect(countRegion()?.textContent).toContain("2 Artikel gefunden"));
      expect((await axe(document.body)).violations).toEqual([]);
    });
  });
});
