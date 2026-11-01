import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { formatEuro } from "../../../src/sections/articles/formatEuro";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, json, renderAt } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Contract (specs/004-article-management/contracts/ui-routes.md, "Article form"; research R10):
//   - `/artikelverwaltung/artikel/neu` (permission `articles.edit`) renders the h1 "Neuer Artikel" and
//     the browser title "Neuer Artikel – KILIAN" inside the real shell (routes via `renderAt`).
//   - Fields in this order: Lieferant (select, active vendors by name), Kategorie (select, active leaves
//     by display name), Name (text), EK netto and VK brutto (decimal text fields, disabled with a hint
//     until a vendor is chosen), EANs (the EAN field).
//   - VK follows the suggestion (EK × Kalkulation, see priceSuggestion.ts) until the User types in VK.
//     Afterwards the hint "Vorschlag: …" and the button "Vorschlag übernehmen" show the suggestion.
//   - Client errors sit at their field (`aria-invalid`, `aria-describedby`); the first invalid field
//     gets the focus. Server 400 codes (`errors` by field: name, buyingPrice, sellingPrice, …) and 409
//     codes (vendorId / categoryId: inactive | notLeaf) are shown at the field they name.
//   - While saving, "Wird gespeichert …" is shown and repeated submits are ignored (one POST).
//   - After a successful create: status bar "Artikel „{name}“ wurde angelegt.", vendor and category stay
//     selected, the other fields are cleared and the focus moves to Name.

const ROUTE = "/artikelverwaltung/artikel/neu";
const ARTICLE_ID = "0195f6a0-0000-7000-8000-000000000001";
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

// Dekowelt (2,50) and Papierhaus (2,00) are active, Altlast is deactivated and must not be listed.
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

// Weihnachten is a parent (not a leaf), Kugeln a deactivated leaf: only Kerzen and Geschenkpapier qualify.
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
const created = {
  id: ARTICLE_ID,
  name: "Stumpenkerze rot",
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Weihnachten | Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  isActive: true,
  eans: [],
  etag: '"1"',
  created: stamp,
  lastChanged: stamp,
};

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
const posts = () =>
  fetchMock.mock.calls.filter(([, init]) => (init as RequestInit | undefined)?.method === "POST");
const optionTexts = (select: HTMLElement) => optionTextsOf(select);

/** Default fake server: vendors, categories, and the create endpoint answering with `post`. */
function serve(post: () => Response = () => json(201, created, { ETag: '"1"' })) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    if (url === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (url === "/api/categories") return Promise.resolve(json(200, categories));
    if (url === "/api/articles" && init?.method === "POST") return Promise.resolve(post());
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
// getByText normalises the no-break space of formatEuro in the DOM to a plain space, so the expected
// text must be normalised the same way.
const suggestionHint = (price: number) =>
  t("articles.form.sellingPrice.suggestion", {
    price: formatEuro(price),
    factor: "2,50",
  }).replace(/\s+/g, " ");
const useSuggestion = () =>
  screen.queryByRole("button", { name: t("articles.form.sellingPrice.useSuggestion") });

/** Waits until the vendors are loaded into the form. */
async function ready() {
  await screen.findByRole("heading", { level: 1, name: t("articles.new.title") });
  await waitFor(async () => expect(await optionTexts(vendorSelect())).toContain("Dekowelt"));
}

/** Picks an option by its text once the list has loaded. */
async function choose(select: HTMLElement, option: string) {
  await waitFor(async () => expect(await optionTexts(select)).toContain(option));
  await chooseOption(select, option);
}

/** Vendor Dekowelt (2,50) and category Weihnachten | Kerzen, Name and buying price typed. */
async function fillValid(name = "Stumpenkerze rot", buying = "3,98") {
  await choose(vendorSelect(), "Dekowelt");
  await choose(categorySelect(), "Weihnachten | Kerzen");
  await userEvent.type(nameField(), name);
  await userEvent.type(buyingField(), buying);
}

describe("Article form page: create (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the title and the fields in the contract order", async () => {
    renderAt(ROUTE);
    await ready();
    await waitFor(() => expect(document.title).toBe("Neuer Artikel – KILIAN"));

    const fields = [
      vendorSelect(),
      categorySelect(),
      nameField(),
      manufacturerField(),
      buyingField(),
      sellingField(),
      screen.getByRole("textbox", { name: t("articles.ean.label") }),
    ];
    for (let index = 1; index < fields.length; index++) {
      expect(
        fields[index - 1]!.compareDocumentPosition(fields[index]!) &
          Node.DOCUMENT_POSITION_FOLLOWING,
      ).toBeTruthy();
    }
    expect(screen.getByRole("button", { name: t("articles.form.save") })).toBeTruthy();
    expect(screen.getByRole("button", { name: t("articles.form.cancel") })).toBeTruthy();
  });

  it("lists only the active vendors by name", async () => {
    renderAt(ROUTE);
    await ready();
    expect(await optionTexts(vendorSelect())).toEqual(["Dekowelt", "Papierhaus"]);
  });

  it("lists only the active leaf categories by display name", async () => {
    renderAt(ROUTE);
    await ready();
    await waitFor(async () => expect(await optionTexts(categorySelect())).toHaveLength(2));
    // Parents are not leaves and the deactivated Kugeln is left out.
    expect(await optionTexts(categorySelect())).toEqual(["Geschenkpapier", "Weihnachten | Kerzen"]);
  });

  it("disables both price fields with a hint until a vendor is chosen", async () => {
    renderAt(ROUTE);
    await ready();

    expect(buyingField()).toHaveProperty("disabled", true);
    expect(sellingField()).toHaveProperty("disabled", true);
    expect(description(buyingField())).toContain(t("articles.form.buyingPrice.needsVendor"));

    await choose(vendorSelect(), "Dekowelt");
    expect(buyingField()).toHaveProperty("disabled", false);
    expect(sellingField()).toHaveProperty("disabled", false);
  });

  it("pre-fills the selling price with the suggestion and follows the buying price", async () => {
    renderAt(ROUTE);
    await ready();
    await choose(vendorSelect(), "Dekowelt");

    // 3,98 × 2,50 = 9,95, rounded up to the next 10 cents.
    await userEvent.type(buyingField(), "3,98");
    await waitFor(() => expect(sellingField()).toHaveProperty("value", "10,00"));
    expect(screen.getByText(suggestionHint(10))).toBeTruthy();
    expect(useSuggestion()).toBeNull();

    await userEvent.clear(buyingField());
    await userEvent.type(buyingField(), "5,00");
    await waitFor(() => expect(sellingField()).toHaveProperty("value", "12,50"));
    expect(screen.getByText(suggestionHint(12.5))).toBeTruthy();
  });

  it("stops following the buying price once the User types in the selling price", async () => {
    renderAt(ROUTE);
    await ready();
    await choose(vendorSelect(), "Dekowelt");
    await userEvent.type(buyingField(), "3,98");
    await waitFor(() => expect(sellingField()).toHaveProperty("value", "10,00"));

    await userEvent.clear(sellingField());
    await userEvent.type(sellingField(), "9,90");
    await userEvent.clear(buyingField());
    await userEvent.type(buyingField(), "5,00");

    expect(sellingField()).toHaveProperty("value", "9,90");
    expect(screen.getByText(suggestionHint(12.5))).toBeTruthy();
    await userEvent.click(
      screen.getByRole("button", { name: t("articles.form.sellingPrice.useSuggestion") }),
    );
    expect(sellingField()).toHaveProperty("value", "12,50");
    expect(useSuggestion()).toBeNull();
  });

  it("warns with a hint, not an error, when the selling price is below the buying price", async () => {
    renderAt(ROUTE);
    await ready();
    await choose(vendorSelect(), "Dekowelt");
    await userEvent.type(buyingField(), "5,00");
    await userEvent.clear(sellingField());
    await userEvent.type(sellingField(), "4,00");

    expect(screen.getByText(t("articles.form.sellingPrice.belowBuying"))).toBeTruthy();
    expect(sellingField().getAttribute("aria-invalid")).not.toBe("true");
  });

  it("shows the above-maximum hint when the suggestion exceeds 99.999,99 €", async () => {
    renderAt(ROUTE);
    await ready();
    await choose(vendorSelect(), "Dekowelt");
    await userEvent.type(buyingField(), "50000,00");

    expect(screen.getByText(t("articles.form.sellingPrice.exceedsMaximum"))).toBeTruthy();
  });

  it("marks empty vendor, category and name at their fields and focuses the first one", async () => {
    renderAt(ROUTE);
    await ready();

    await userEvent.click(saveButton());

    expect(vendorSelect().getAttribute("aria-invalid")).toBe("true");
    expect(description(vendorSelect())).toContain(t("articles.error.vendor.required"));
    expect(categorySelect().getAttribute("aria-invalid")).toBe("true");
    expect(description(categorySelect())).toContain(t("articles.error.category.required"));
    expect(nameField().getAttribute("aria-invalid")).toBe("true");
    expect(description(nameField())).toContain(t("articles.error.name.required"));
    expect(document.activeElement).toBe(vendorSelect());
    expect(posts()).toHaveLength(0);
  });

  it("requires both prices once a vendor is chosen", async () => {
    renderAt(ROUTE);
    await ready();
    await choose(vendorSelect(), "Dekowelt");
    await choose(categorySelect(), "Weihnachten | Kerzen");
    await userEvent.type(nameField(), "Stumpenkerze rot");

    await userEvent.click(saveButton());

    expect(buyingField().getAttribute("aria-invalid")).toBe("true");
    expect(description(buyingField())).toContain(t("articles.error.price.required"));
    expect(sellingField().getAttribute("aria-invalid")).toBe("true");
    expect(description(sellingField())).toContain(t("articles.error.price.required"));
    expect(document.activeElement).toBe(buyingField());
    expect(posts()).toHaveLength(0);
  });

  it.each([
    ["abc", "articles.error.price.format"],
    ["3,999", "articles.error.price.tooManyDecimals"],
    ["0", "articles.error.price.outOfRange"],
  ] as const)("refuses the buying price %s at its field", async (value, key) => {
    renderAt(ROUTE);
    await ready();
    await fillValid("Stumpenkerze rot", value);

    await userEvent.click(saveButton());

    expect(buyingField().getAttribute("aria-invalid")).toBe("true");
    expect(description(buyingField())).toContain(t(key));
    expect(posts()).toHaveLength(0);
  });

  it("maps server validation codes (400) to the fields", async () => {
    serve(() =>
      json(400, {
        status: 400,
        traceId: "t",
        errors: { name: ["tooLong"], buyingPrice: ["outOfRange"] },
      }),
    );
    renderAt(ROUTE);
    await ready();
    await fillValid();

    await userEvent.click(saveButton());

    await waitFor(() => expect(nameField().getAttribute("aria-invalid")).toBe("true"));
    expect(description(nameField())).toContain(t("articles.error.name.tooLong"));
    expect(description(buyingField())).toContain(t("articles.error.price.outOfRange"));
    expect(screen.queryByText(t("articles.created", { name: "Stumpenkerze rot" }))).toBeNull();
  });

  it("maps a refused vendor and category (409) to their fields", async () => {
    serve(() =>
      json(409, {
        status: 409,
        traceId: "t",
        errors: { vendorId: ["inactive"], categoryId: ["notLeaf"] },
      }),
    );
    renderAt(ROUTE);
    await ready();
    await fillValid();

    await userEvent.click(saveButton());

    await waitFor(() => expect(vendorSelect().getAttribute("aria-invalid")).toBe("true"));
    expect(description(vendorSelect())).toContain(t("articles.error.vendor.inactive"));
    expect(description(categorySelect())).toContain(t("articles.error.category.notLeaf"));
  });

  it("keeps the values after a failed save and saves again on retry", async () => {
    renderAt(ROUTE);
    await ready();
    await fillValid();
    const defaultImpl = fetchMock.getMockImplementation()!;
    fetchMock.mockImplementation((url: string, init?: RequestInit) =>
      init?.method === "POST" ? Promise.reject(new TypeError("offline")) : defaultImpl(url, init),
    );

    await userEvent.click(saveButton());

    expect(await screen.findByText(t("common.saveFailed"))).toBeTruthy();
    expect(nameField()).toHaveProperty("value", "Stumpenkerze rot");
    expect(buyingField()).toHaveProperty("value", "3,98");

    fetchMock.mockImplementation(defaultImpl);
    await userEvent.click(saveButton());
    expect(
      await screen.findByText(t("articles.created", { name: "Stumpenkerze rot" })),
    ).toBeTruthy();
  });

  it("disables Speichern while saving and ignores repeated submits", async () => {
    renderAt(ROUTE);
    await ready();
    await fillValid();
    const defaultImpl = fetchMock.getMockImplementation()!;
    let release!: () => void;
    const gate = new Promise<void>((resolve) => (release = resolve));
    fetchMock.mockImplementation(async (url: string, init?: RequestInit) => {
      if (init?.method === "POST") await gate;
      return defaultImpl(url, init);
    });

    await userEvent.click(saveButton());

    const saving = await screen.findByRole("button", { name: t("articles.form.saving") });
    expect(saving).toHaveProperty("disabled", true);
    const form = saving.closest("form")!;
    fireEvent.submit(form);
    fireEvent.submit(form);

    release();
    expect(
      await screen.findByText(t("articles.created", { name: "Stumpenkerze rot" })),
    ).toBeTruthy();
    expect(posts()).toHaveLength(1);
  });

  it("creates the article, keeps vendor and category, clears the rest and focuses the name", async () => {
    renderAt(ROUTE);
    await ready();
    await fillValid();
    expect(sellingField()).toHaveProperty("value", "10,00");

    await userEvent.click(saveButton());

    expect(
      await screen.findByText(t("articles.created", { name: "Stumpenkerze rot" })),
    ).toBeTruthy();
    const [url, init] = posts()[0] as [string, RequestInit];
    expect(url).toBe("/api/articles");
    expect((init.headers as Record<string, string>)["Content-Type"]).toBe("application/json");
    expect(JSON.parse(init.body as string)).toMatchObject({
      name: "Stumpenkerze rot",
      vendorId: DEKOWELT,
      categoryId: KERZEN,
      buyingPrice: 3.98,
      sellingPrice: 10,
      eans: [],
    });

    expect(vendorSelect().textContent).toBe("Dekowelt");
    expect(categorySelect().textContent).toBe("Weihnachten | Kerzen");
    expect(nameField()).toHaveProperty("value", "");
    expect(buyingField()).toHaveProperty("value", "");
    expect(sellingField()).toHaveProperty("value", "");
    await waitFor(() => expect(document.activeElement).toBe(nameField()));
  });

  it("leaves with Abbrechen and saves nothing", async () => {
    const router = renderAt(ROUTE, admin, ["/artikelverwaltung/artikel", ROUTE]);
    await ready();
    await fillValid();

    await userEvent.click(screen.getByRole("button", { name: t("articles.form.cancel") }));

    expect(router.state.location.pathname).toBe("/artikelverwaltung/artikel");
    expect(posts()).toHaveLength(0);
  });

  it("shows the forbidden page for a user without articles.edit and sends no vendor request", async () => {
    renderAt(ROUTE, viewer);

    expect(await screen.findByText(t("error.forbidden.title"))).toBeTruthy();
    expect(
      fetchMock.mock.calls.filter(([url]) => /^\/api\/(vendors|categories)/.test(String(url))),
    ).toHaveLength(0);
    expect(within(document.body).queryByRole("combobox")).toBeNull();
  });

  it("sends the EANs and a generated custom EAN, and shows an EAN another article carries at the field", async () => {
    serve(() =>
      json(409, {
        status: 409,
        traceId: "t",
        code: "eanAssigned",
        ean: "4006381333931",
        article: { id: ARTICLE_ID, name: "Stumpenkerze rot" },
      }),
    );
    renderAt(ROUTE);
    await ready();
    await fillValid();
    await userEvent.type(
      screen.getByRole("textbox", { name: t("articles.ean.label") }),
      "4006381333931{Enter}",
    );
    await userEvent.click(screen.getByRole("button", { name: t("articles.ean.generate") }));

    await userEvent.click(saveButton());

    const message = t("articles.ean.error.assigned", {
      ean: "4006381333931",
      name: "Stumpenkerze rot",
    });
    expect(
      await screen.findByText(
        (_, element) => element?.tagName === "P" && element.textContent === message,
      ),
    ).toBeTruthy();
    expect(JSON.parse(posts()[0]![1].body as string)).toMatchObject({
      eans: ["4006381333931"],
      generateCustomEan: true,
    });
  });

  it("shows the manufacturer number field with its hint, and sends it trimmed (or null when empty)", async () => {
    renderAt(ROUTE);
    await ready();
    await fillValid();
    expect(description(manufacturerField())).toBe("Optional. Pro Lieferant eindeutig.");

    await userEvent.click(saveButton());
    await screen.findByText(t("articles.created", { name: "Stumpenkerze rot" }));
    expect(JSON.parse(posts()[0]![1].body as string)).toMatchObject({ manufacturerNumber: null });

    await userEvent.type(nameField(), "Teelicht");
    await userEvent.type(manufacturerField(), "  HK-77 ");
    await userEvent.type(buyingField(), "1,00");
    await userEvent.click(saveButton());
    await waitFor(() => expect(posts()).toHaveLength(2));
    expect(JSON.parse(posts()[1]![1].body as string)).toMatchObject({
      manufacturerNumber: "HK-77",
    });
  });

  it("refuses more than 50 characters at the field without sending", async () => {
    renderAt(ROUTE);
    await ready();
    await fillValid();
    fireEvent.change(manufacturerField(), { target: { value: "x".repeat(51) } });

    await userEvent.click(saveButton());

    await waitFor(() => expect(manufacturerField().getAttribute("aria-invalid")).toBe("true"));
    expect(description(manufacturerField())).toContain(
      t("articles.error.manufacturerNumber.tooLong"),
    );
    expect(posts()).toHaveLength(0);
    expect(document.activeElement).toBe(manufacturerField());
  });

  it("maps the server code tooLong of the manufacturer number to its field", async () => {
    serve(() =>
      json(400, { status: 400, traceId: "t", errors: { manufacturerNumber: ["tooLong"] } }),
    );
    renderAt(ROUTE);
    await ready();
    await fillValid();

    await userEvent.click(saveButton());

    await waitFor(() => expect(manufacturerField().getAttribute("aria-invalid")).toBe("true"));
    expect(description(manufacturerField())).toContain("Höchstens 50 Zeichen.");
  });

  it("shows a manufacturer number another article carries at the field, with the article as a link", async () => {
    serve(() =>
      json(409, {
        status: 409,
        traceId: "t",
        code: "manufacturerNumberAssigned",
        manufacturerNumber: "HK-77",
        article: { id: ARTICLE_ID, name: "Teelicht weiß" },
      }),
    );
    renderAt(ROUTE);
    await ready();
    await fillValid();
    await userEvent.type(manufacturerField(), "HK-77");

    await userEvent.click(saveButton());

    const message = await screen.findByText(
      (_, element) =>
        element?.tagName === "P" &&
        element.textContent ===
          "Die Herstellerartikelnummer ist beim Artikel „Teelicht weiß“ bereits vergeben.",
    );
    expect(within(message).getByRole("link", { name: "Teelicht weiß" }).getAttribute("href")).toBe(
      `/artikelverwaltung/artikel/${ARTICLE_ID}`,
    );
    expect(manufacturerField().getAttribute("aria-invalid")).toBe("true");
    expect(document.activeElement).toBe(manufacturerField());
    expect(description(manufacturerField())).toContain("bereits vergeben");
    expect(nameField()).toHaveProperty("value", "Stumpenkerze rot");

    // Typing in the field takes the message away.
    await userEvent.type(manufacturerField(), "2");
    expect(screen.queryByText(/bereits vergeben/)).toBeNull();
  });

  it("has no axe violations, empty and with the errors shown", async () => {
    renderAt(ROUTE);
    await ready();
    expect((await axe(document.body)).violations).toEqual([]);

    await userEvent.click(saveButton());
    await waitFor(() => expect(vendorSelect().getAttribute("aria-invalid")).toBe("true"));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
