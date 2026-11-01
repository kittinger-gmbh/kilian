import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { formatEuro } from "../../../src/sections/articles/formatEuro";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json, renderAt } from "../detailsTestUtils";
import { optionTextsOf } from "../selectHelpers";

// Contract (specs/004-article-management/contracts/ui-routes.md, "Article form", edit mode; research R10):
//   - `/artikelverwaltung/artikel/:id/bearbeiten` (permission `articles.edit`) renders the form of the
//     create page, filled with the article from GET /api/articles/{id} (values, EANs, ETag).
//   - h1 "{name} bearbeiten", browser title "{name} bearbeiten – KILIAN", back link "Zurück".
//   - The selling price is stored and never changes by itself. The suggestion hint and the button
//     "Vorschlag übernehmen" show whenever the field differs from the suggestion.
//   - A current vendor or category that is deactivated stays listed and selected, "(deaktiviert)".
//   - Save sends PUT /api/articles/{id} with `If-Match` = the ETag of the load, navigates to the
//     details page and shows "Artikel „{name}“ wurde gespeichert." there.
//   - 412: the warning "Der Artikel wurde inzwischen geändert. Die aktuellen Werte werden angezeigt."
//     and a new GET; the form shows those values and the next save uses the new ETag.
//   - 404 (on save or on load): back to the list with "Der Artikel existiert nicht mehr.".
//   - Abbrechen returns to where the person came from (the details page) and saves nothing.
//   Texts without a key in de.ts yet are written out as the contract words them.

const ID = "0195f6a0-0000-7000-8000-000000000001";
const LIST = "/artikelverwaltung/artikel";
const DETAILS = `${LIST}/${ID}`;
const EDIT = `${DETAILS}/bearbeiten`;
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const PAPIERHAUS = "00000000-0000-0000-0000-0000000000a2";
const ALTLAST = "00000000-0000-0000-0000-0000000000a3";
const WEIHNACHTEN = "00000000-0000-0000-0000-0000000000c1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";
const KUGELN = "00000000-0000-0000-0000-0000000000c3";
const GESCHENKPAPIER = "00000000-0000-0000-0000-0000000000c4";
const base = "http://localhost";

const account = {
  id: "00000000-0000-0000-0000-0000000000b1",
  accountNumber: 4020,
  name: "Erlöse 20 %",
  isActive: true,
};

// Altlast is deactivated: it is listed only while an article still carries it.
const vendors = [
  {
    id: DEKOWELT,
    name: "Dekowelt",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 1,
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

// Weihnachten is a parent; Kugeln is a deactivated leaf (listed only while an article carries it).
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

const stamp = { at: new Date(2026, 2, 1, 9, 0).toISOString(), by: "Erika Muster" };
const changedStamp = { at: new Date(2026, 2, 5, 8, 0).toISOString(), by: "Max Beispiel" };

/** The article as GET /api/articles/{id} returns it (ArticleDetails). */
interface Stored {
  id: string;
  name: string;
  manufacturerNumber?: string | null;
  vendor: { id: string; name: string; isActive: boolean };
  category: { id: string; displayName: string; isActive: boolean };
  buyingPrice: number;
  sellingPrice: number;
  isActive: boolean;
  stockTotal: number;
  stock: { total: number; locations: unknown[] };
  eans: { ean: string; isCustom: boolean }[];
  created: typeof stamp;
  lastChanged: typeof stamp;
}

const fresh = (overrides: Partial<Stored> = {}): Stored => ({
  id: ID,
  name: "Stumpenkerze rot",
  manufacturerNumber: "HK-1042",
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Weihnachten | Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  isActive: true,
  eans: [{ ean: "4006381333931", isCustom: false }],
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  created: stamp,
  lastChanged: stamp,
  ...overrides,
});

const viewer: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};

const fetchMock = vi.fn();
/** The article as the fake server holds it; tests change it to simulate another editor. */
let article: Stored;
/** The ETag the fake server currently answers with. */
let version: string;

const puts = () =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      url === `/api/articles/${ID}` && (init as RequestInit | undefined)?.method === "PUT",
  );
const itemGets = () =>
  fetchMock.mock.calls.filter(
    ([url, init]) => url === `/api/articles/${ID}` && !(init as RequestInit | undefined)?.method,
  );
const optionTexts = (select: HTMLElement) => optionTextsOf(select);

/** Applies a save like the server: the fields are replaced and the ETag moves on. */
function applySave(init: RequestInit): Response {
  const body = JSON.parse(init.body as string) as {
    name: string;
    manufacturerNumber?: string | null;
    buyingPrice: number;
    sellingPrice: number;
    eans: string[];
  };
  article = {
    ...article,
    name: body.name,
    manufacturerNumber: body.manufacturerNumber ?? null,
    buyingPrice: body.buyingPrice,
    sellingPrice: body.sellingPrice,
    eans: body.eans.map((ean) => ({ ean, isCustom: false })),
    lastChanged: changedStamp,
  };
  version = '"2"';
  return json(200, article, { ETag: version });
}

/** Default fake server: vendors, categories, the article (GET, PUT) and an empty history. */
function serve() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname } = new URL(url, base);
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (pathname === "/api/articles")
      return Promise.resolve(
        json(200, { items: [], page: 1, pageSize: 50, pageCount: 1, matchCount: 0, totalCount: 0 }),
      );
    if (url === `/api/articles/${ID}/history`) return Promise.resolve(json(200, []));
    if (url === `/api/articles/${ID}` && init?.method === "PUT")
      return Promise.resolve(applySave(init));
    if (url === `/api/articles/${ID}`)
      return Promise.resolve(json(200, article, { ETag: version }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** The visible text of everything the field points to with aria-describedby. */
function description(field: HTMLElement) {
  return (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

const vendorSelect = () =>
  screen.getByRole("combobox", { name: new RegExp(`^${t("articles.form.vendor")}`) });
const categorySelect = () =>
  screen.getByRole("combobox", { name: new RegExp(`^${t("articles.form.category")}`) });
const nameField = () => screen.getByRole("textbox", { name: t("articles.form.name") });
const manufacturerField = () =>
  screen.getByRole("textbox", { name: t("articles.form.manufacturerNumber") });
const buyingField = () => screen.getByRole("textbox", { name: t("articles.form.buyingPrice") });
const sellingField = () => screen.getByRole("textbox", { name: t("articles.form.sellingPrice") });
const saveButton = () => screen.getByRole("button", { name: t("articles.form.save") });
// getByText normalises the no-break space of formatEuro in the DOM to a plain space.
const suggestionHint = (price: number) =>
  t("articles.form.sellingPrice.suggestion", {
    price: formatEuro(price),
    factor: "2,50",
  }).replace(/\s+/g, " ");
const useSuggestion = () =>
  screen.queryByRole("button", { name: t("articles.form.sellingPrice.useSuggestion") });
const conflictText = "Der Artikel wurde inzwischen geändert. Die aktuellen Werte werden angezeigt.";
const goneText = "Der Artikel existiert nicht mehr.";

/** Waits until the article is loaded into the form: title, vendors, categories and name. */
async function ready(name = "Stumpenkerze rot") {
  await screen.findByRole("heading", { level: 1, name: `${name} bearbeiten` });
  await waitFor(async () => expect(await optionTexts(vendorSelect())).toContain("Dekowelt"));
  await waitFor(async () =>
    expect(await optionTexts(categorySelect())).toContain("Weihnachten | Kerzen"),
  );
  await waitFor(() => expect(nameField()).toHaveProperty("value", name));
}

async function retype(field: HTMLElement, value: string) {
  await userEvent.clear(field);
  await userEvent.type(field, value);
}

describe("Article form page: edit (US4)", () => {
  beforeEach(() => {
    setViewport(false);
    article = fresh();
    version = '"1"';
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("loads the article into the form with its values, EANs and the edit title", async () => {
    renderAt(EDIT);
    await ready();

    await waitFor(() => expect(document.title).toBe("Stumpenkerze rot bearbeiten – KILIAN"));
    expect(vendorSelect().textContent).toBe("Dekowelt");
    expect(categorySelect().textContent).toBe("Weihnachten | Kerzen");
    expect(manufacturerField()).toHaveProperty("value", "HK-1042");
    expect(buyingField()).toHaveProperty("value", "3,98");
    expect(sellingField()).toHaveProperty("value", "10,00");
    expect(screen.getByText("4 006381 333931")).toBeTruthy();
    expect(screen.getByText(t("common.back"))).toBeTruthy();
    expect(itemGets()).toHaveLength(1);
  });

  it("keeps the stored selling price and offers the suggestion when it differs", async () => {
    article = fresh({ sellingPrice: 9.9 });
    renderAt(EDIT);
    await ready();

    expect(sellingField()).toHaveProperty("value", "9,90");
    // 3,98 × 2,50 = 9,95, rounded up to 10,00.
    expect(screen.getByText(suggestionHint(10))).toBeTruthy();
    await userEvent.click(
      screen.getByRole("button", { name: t("articles.form.sellingPrice.useSuggestion") }),
    );
    expect(sellingField()).toHaveProperty("value", "10,00");
    expect(useSuggestion()).toBeNull();
  });

  it("never changes the selling price when the buying price changes", async () => {
    article = fresh({ sellingPrice: 9.9 });
    renderAt(EDIT);
    await ready();

    await retype(buyingField(), "5,00");

    expect(sellingField()).toHaveProperty("value", "9,90");
    expect(screen.getByText(suggestionHint(12.5))).toBeTruthy();
    expect(useSuggestion()).not.toBeNull();
  });

  it("lists a current deactivated vendor and category selected and marked (deaktiviert)", async () => {
    article = fresh({
      vendor: { id: ALTLAST, name: "Altlast", isActive: false },
      category: { id: KUGELN, displayName: "Weihnachten | Kugeln", isActive: false },
    });
    renderAt(EDIT);
    await ready();

    expect(vendorSelect().textContent).toBe(
      t("articles.form.option.inactive", { name: "Altlast" }),
    );
    expect(await optionTexts(vendorSelect())).toContain(
      t("articles.form.option.inactive", { name: "Altlast" }),
    );
    expect(categorySelect().textContent).toBe(
      t("articles.form.option.inactive", { name: "Weihnachten | Kugeln" }),
    );
    expect(await optionTexts(categorySelect())).toContain(
      t("articles.form.option.inactive", { name: "Weihnachten | Kugeln" }),
    );
    // Only the current one is added: Papierhaus is active and listed, the other deactivated stay out.
    expect(await optionTexts(vendorSelect())).toContain("Papierhaus");
    expect(await optionTexts(categorySelect())).not.toContain("Weihnachten | Kugeln");
  });

  it("saves with If-Match, goes to the details page and says it was saved", async () => {
    renderAt(EDIT);
    await ready();

    await retype(nameField(), "Stumpenkerze dunkelrot");
    await userEvent.click(saveButton());

    await waitFor(() => expect(puts()).toHaveLength(1));
    const [, init] = puts()[0] as [string, RequestInit];
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"1"');
    expect((init.headers as Record<string, string>)["Content-Type"]).toBe("application/json");
    expect(JSON.parse(init.body as string)).toMatchObject({
      name: "Stumpenkerze dunkelrot",
      vendorId: DEKOWELT,
      categoryId: KERZEN,
      buyingPrice: 3.98,
      sellingPrice: 10,
      eans: ["4006381333931"],
      generateCustomEan: false,
    });
    expect(
      await screen.findByText(t("articles.saved", { name: "Stumpenkerze dunkelrot" })),
    ).toBeTruthy();
  });

  it("sends a changed manufacturer number, and null when the field is emptied", async () => {
    renderAt(EDIT);
    await ready();

    await retype(manufacturerField(), "HK-2000");
    await userEvent.click(saveButton());
    await waitFor(() => expect(puts()).toHaveLength(1));
    expect(JSON.parse((puts()[0] as [string, RequestInit])[1].body as string)).toMatchObject({
      manufacturerNumber: "HK-2000",
    });
  });

  it("sends null when the manufacturer number is emptied", async () => {
    renderAt(EDIT);
    await ready();

    await userEvent.clear(manufacturerField());
    await userEvent.click(saveButton());

    await waitFor(() => expect(puts()).toHaveLength(1));
    expect(JSON.parse((puts()[0] as [string, RequestInit])[1].body as string)).toMatchObject({
      manufacturerNumber: null,
    });
  });

  it("navigates to the details page after a successful save", async () => {
    const router = renderAt(EDIT);
    await ready();

    await retype(nameField(), "Stumpenkerze dunkelrot");
    await userEvent.click(saveButton());

    await waitFor(() => expect(router.state.location.pathname).toBe(DETAILS));
  });

  it("on 412 warns, shows the current values and saves again with the new ETag", async () => {
    renderAt(EDIT);
    await ready();
    // Another editor changes the article after it was loaded here.
    article = fresh({ name: "Stumpenkerze grün", sellingPrice: 11 });
    version = '"5"';
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "PUT"
        ? Promise.resolve(json(412, { status: 412, traceId: "x" }))
        : defaultImpl(url, init),
    );

    await retype(nameField(), "Stumpenkerze dunkelrot");
    await userEvent.click(saveButton());

    expect(await screen.findByText(conflictText)).toBeTruthy();
    await waitFor(() => expect(nameField()).toHaveProperty("value", "Stumpenkerze grün"));
    expect(sellingField()).toHaveProperty("value", "11,00");
    expect(itemGets().length).toBeGreaterThanOrEqual(2);

    fetchMock.mockImplementation(defaultImpl);
    await userEvent.click(saveButton());

    await waitFor(() => expect(puts()).toHaveLength(2));
    const [, init] = puts()[1] as [string, RequestInit];
    expect((init.headers as Record<string, string>)["If-Match"]).toBe('"5"');
  });

  it("on 404 on save goes back to the list with the gone message", async () => {
    const router = renderAt(EDIT);
    await ready();
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "PUT"
        ? Promise.resolve(new Response(null, { status: 404 }))
        : defaultImpl(url, init),
    );

    await userEvent.click(saveButton());

    expect(await screen.findByText(goneText)).toBeTruthy();
    expect(router.state.location.pathname).toBe(LIST);
  });

  it("on 404 when the article is opened goes back to the list with the gone message", async () => {
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      url === `/api/articles/${ID}`
        ? Promise.resolve(new Response(null, { status: 404 }))
        : defaultImpl(url, init),
    );

    const router = renderAt(EDIT);

    expect(await screen.findByText(goneText)).toBeTruthy();
    await waitFor(() => expect(router.state.location.pathname).toBe(LIST));
  });

  it("validates like the create form and sends nothing when the name is empty", async () => {
    renderAt(EDIT);
    await ready();

    await userEvent.clear(nameField());
    await userEvent.click(saveButton());

    expect(nameField().getAttribute("aria-invalid")).toBe("true");
    expect(description(nameField())).toContain(t("articles.error.name.required"));
    expect(document.activeElement).toBe(nameField());
    expect(puts()).toHaveLength(0);
  });

  it("leaves with Abbrechen to the details page and saves nothing", async () => {
    const router = renderAt(EDIT, admin, [DETAILS, EDIT]);
    await ready();
    await retype(nameField(), "Stumpenkerze dunkelrot");

    await userEvent.click(screen.getByRole("button", { name: t("articles.form.cancel") }));

    await waitFor(() => expect(router.state.location.pathname).toBe(DETAILS));
    expect(puts()).toHaveLength(0);
  });

  it("shows the forbidden page for a user without articles.edit and sends no article request", async () => {
    renderAt(EDIT, viewer);

    expect(await screen.findByText(t("error.forbidden.title"))).toBeTruthy();
    expect(
      fetchMock.mock.calls.filter(([url]) => String(url).startsWith(`/api/articles/${ID}`)),
    ).toHaveLength(0);
    expect(within(document.body).queryByRole("combobox")).toBeNull();
  });

  it("has no axe violations, loaded and with the errors shown", async () => {
    renderAt(EDIT);
    await ready();
    expect((await axe(document.body)).violations).toEqual([]);

    await userEvent.clear(nameField());
    await userEvent.click(saveButton());
    await waitFor(() => expect(nameField().getAttribute("aria-invalid")).toBe("true"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
