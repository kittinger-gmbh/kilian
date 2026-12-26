import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { json, renderAt } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Feature 017 (ui-routes.md "Artikelverwaltung"; FR-005, FR-007 to FR-010): commission articles in the article form.

const ARTICLE = "0195f6a0-0000-7000-8000-000000000001";
const BUILT_IN = "00000000-0000-7000-8000-000000000101";
const vendors = [
  {
    id: "v1",
    name: "Atelier",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v"',
  },
];

const category = (
  id: string,
  displayName: string,
  flags: { isBuiltIn?: boolean; isCommission?: boolean; isLeaf?: boolean } = {},
) => ({
  id,
  name: displayName,
  displayName,
  parentId: null,
  proceedsAccount: null,
  isActive: true,
  isLeaf: flags.isLeaf ?? true,
  subcategoryCount: 0,
  activeArticleCount: 0,
  isBuiltIn: flags.isBuiltIn ?? false,
  isCommission: flags.isCommission ?? false,
  etag: `"${id}"`,
});
// The built-in category is a leaf while it has no subcategory; it is never offered either way.
const categories = [
  category("n1", "Kerzen"),
  category("n2", "Papier"),
  category(BUILT_IN, "Kommissionsware", { isBuiltIn: true, isCommission: true }),
  category("k1", "Kommissionsware | Karten", { isCommission: true }),
  category("k2", "Kommissionsware | Keramik", { isCommission: true }),
];

const stamp = { at: "2026-03-01T09:00:00Z", by: "Erika" };
const articleOf = (categoryId: string, extra: object) => ({
  id: ARTICLE,
  name: "Schale",
  manufacturerNumber: null,
  vendor: { id: "v1", name: "Atelier", isActive: true },
  category: {
    id: categoryId,
    displayName: categories.find((c) => c.id === categoryId)!.displayName,
    isActive: true,
  },
  isCommission: categoryId.startsWith("k"),
  buyingPrice: null,
  sellingPrice: null,
  valuation: null,
  isActive: true,
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  eans: [],
  etag: '"1"',
  created: stamp,
  lastChanged: stamp,
  ...extra,
});

const fetchMock = vi.fn();
let article: object;
let saveAnswer: () => Response;

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const method = init?.method ?? "GET";
    if (url === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (url === "/api/categories") return Promise.resolve(json(200, categories));
    if (method === "POST" || method === "PUT") return Promise.resolve(saveAnswer());
    if (url === `/api/articles/${ARTICLE}`)
      return Promise.resolve(json(200, article, { ETag: '"1"' }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const sent = () =>
  fetchMock.mock.calls
    .filter(([, init]) => ["POST", "PUT"].includes((init as RequestInit | undefined)?.method ?? ""))
    .map(([, init]) => JSON.parse((init as RequestInit).body as string) as Record<string, unknown>);

const vendorSelect = () => screen.getByRole("combobox", { name: /^Lieferant/ });
const categorySelect = () => screen.getByRole("combobox", { name: /^Kategorie/ });
const textbox = (name: string) => screen.getByRole<HTMLInputElement>("textbox", { name });
const save = () => userEvent.click(screen.getByRole("button", { name: t("articles.form.save") }));
const describedText = (field: HTMLElement) =>
  (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");

async function choose(select: () => HTMLElement, option: string) {
  await waitFor(async () => expect(await optionTextsOf(select())).toContain(option));
  await chooseOption(select(), option);
}

async function openNew(path = "/artikel/neu") {
  renderAt(path);
  await screen.findByRole("heading", { level: 1, name: t("articles.new.title") });
  await choose(vendorSelect, "Atelier");
}

describe("Article form for commission articles", () => {
  beforeEach(() => {
    setViewport(false);
    saveAnswer = () => json(201, articleOf("k1", {}), { ETag: '"1"' });
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("offers the subcategories of Kommissionsware but not the category itself", async () => {
    await openNew();

    await waitFor(async () =>
      expect(await optionTextsOf(categorySelect())).toEqual([
        "Kerzen",
        "Kommissionsware | Karten",
        "Kommissionsware | Keramik",
        "Papier",
      ]),
    );
  });

  it("marks both prices as optional, hints at the till and has no Bewertung", async () => {
    await openNew();
    await choose(categorySelect, "Kerzen");
    expect(textbox("EK netto")).toBeTruthy();
    expect(textbox("Bewertung")).toBeTruthy();

    await choose(categorySelect, "Kommissionsware | Karten");

    expect(textbox("EK netto (optional)")).toBeTruthy();
    const selling = textbox("VK brutto (optional)");
    expect(describedText(selling)).toContain("Ohne Preis wird er an der Kassa eingegeben.");
    expect(screen.queryByRole("textbox", { name: "Bewertung" })).toBeNull();
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("shows the suggestion for a buying price without filling it in", async () => {
    await openNew();
    await choose(categorySelect, "Kommissionsware | Karten");
    expect(screen.queryByText(/^Vorschlag:/)).toBeNull();

    await userEvent.type(textbox("EK netto (optional)"), "2");

    expect(screen.getByText(/^Vorschlag: 5,00/)).toBeTruthy();
    expect(textbox("VK brutto (optional)").value).toBe("");
    await userEvent.click(
      screen.getByRole("button", { name: t("articles.form.sellingPrice.useSuggestion") }),
    );
    expect(textbox("VK brutto (optional)").value).toBe("5,00");
  });

  it("still fills in the suggestion for a normal category", async () => {
    await openNew();
    await choose(categorySelect, "Kommissionsware | Karten");
    await userEvent.type(textbox("EK netto (optional)"), "2");
    await choose(categorySelect, "Kerzen");

    expect(textbox("VK brutto").value).toBe("5,00");
  });

  it("saves without any price and without a valuation", async () => {
    await openNew();
    await choose(categorySelect, "Kerzen");
    await userEvent.type(textbox("Bewertung"), "1");
    await choose(categorySelect, "Kommissionsware | Karten");
    await userEvent.type(textbox("Name"), "Karten");
    await save();

    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(sent()[0]).toMatchObject({
      categoryId: "k1",
      buyingPrice: null,
      sellingPrice: null,
      valuation: null,
    });
    // The next article keeps vendor and category and starts without prices again.
    await waitFor(() => expect(textbox("Name").value).toBe(""));
    expect(textbox("VK brutto (optional)").value).toBe("");
  });

  it("checks an entered price of a commission article", async () => {
    await openNew();
    await choose(categorySelect, "Kommissionsware | Karten");
    await userEvent.type(textbox("Name"), "Karten");
    await userEvent.type(textbox("VK brutto (optional)"), "0");
    await save();

    const selling = textbox("VK brutto (optional)");
    expect(selling.getAttribute("aria-invalid")).toBe("true");
    expect(describedText(selling)).toContain(t("articles.error.price.outOfRange"));
    expect(sent()).toHaveLength(0);
  });

  it("still requires both prices for a normal article", async () => {
    await openNew();
    await choose(categorySelect, "Kerzen");
    await userEvent.type(textbox("Name"), "Kerze");
    await save();

    expect(textbox("EK netto").getAttribute("aria-invalid")).toBe("true");
    expect(textbox("VK brutto").getAttribute("aria-invalid")).toBe("true");
    expect(sent()).toHaveLength(0);
  });

  it.each([
    ["builtInCategory", "Artikel gehören in eine Unterkategorie von „Kommissionsware“."],
    ["commissionBoundary", "Ein Artikel kann nicht zwischen Ware und Kommissionsware wechseln."],
  ])("explains a refused category (%s) at the field", async (code, message) => {
    saveAnswer = () => json(409, { status: 409, traceId: "t", errors: { categoryId: [code] } });
    await openNew();
    await choose(categorySelect, "Kommissionsware | Karten");
    await userEvent.type(textbox("Name"), "Karten");
    await save();

    await waitFor(() => expect(categorySelect().getAttribute("aria-invalid")).toBe("true"));
    expect(screen.getByText(message)).toBeTruthy();
  });

  it("explains a refused valuation", async () => {
    saveAnswer = () =>
      json(400, { status: 400, traceId: "t", errors: { valuation: ["notAllowed"] } });
    await openNew();
    await choose(categorySelect, "Kommissionsware | Karten");
    await userEvent.type(textbox("Name"), "Karten");
    await save();

    expect(await screen.findByText("Kommissionsware hat keine Bewertung.")).toBeTruthy();
  });

  it("offers only commission subcategories when a commission article is edited", async () => {
    article = articleOf("k1", { sellingPrice: 3.5 });
    saveAnswer = () => json(200, article, { ETag: '"2"' });
    renderAt(`/artikel/${ARTICLE}/bearbeiten`);
    await screen.findByRole("heading", { level: 1, name: /Schale/ });

    expect(await optionTextsOf(categorySelect())).toEqual([
      "Kommissionsware | Karten",
      "Kommissionsware | Keramik",
    ]);
    expect(textbox("EK netto (optional)").value).toBe("");
    expect(textbox("VK brutto (optional)").value).toBe("3,50");

    await userEvent.clear(textbox("VK brutto (optional)"));
    await save();
    await waitFor(() => expect(sent()).toHaveLength(1));
    expect(sent()[0]).toMatchObject({ sellingPrice: null, buyingPrice: null, valuation: null });
  });

  it("offers no commission subcategory when a normal article is edited", async () => {
    article = articleOf("n1", { buyingPrice: 1, sellingPrice: 2 });
    renderAt(`/artikel/${ARTICLE}/bearbeiten`);
    await screen.findByRole("heading", { level: 1, name: /Schale/ });

    expect(await optionTextsOf(categorySelect())).toEqual(["Kerzen", "Papier"]);
  });

  it("offers no commission subcategory in a form opened from a delivery", async () => {
    // The vendor is fixed by the delivery.
    renderAt("/artikel/neu?returnTo=%2Fstart%2Flagerbewegungen%2Fm1&vendorId=v1");
    await screen.findByRole("heading", { level: 1, name: t("articles.new.title") });

    await waitFor(async () =>
      expect(await optionTextsOf(categorySelect())).toEqual(["Kerzen", "Papier"]),
    );
  });

  it("keeps the fields of the contract order for a commission article", async () => {
    await openNew();
    await choose(categorySelect, "Kommissionsware | Karten");
    const form = textbox("Name").closest("form")!;
    const labels = within(form)
      .getAllByRole("textbox")
      .map((input) => (input as HTMLInputElement).labels?.[0]?.textContent);
    expect(labels.slice(0, 4)).toEqual([
      "Name",
      "Herstellerartikelnummer",
      "EK netto (optional)",
      "VK brutto (optional)",
    ]);
  });
});
