// Red until T044: the article form has no "Bewertung" field and the details page shows no "Bewertung" yet.
// Contract (specs/006-inventur/contracts/ui-routes.md "Articles (changed)"; research R6; T039, T044):
//   - Article form (`ArticleFormPage`, create and edit): the optional field "Bewertung" (euro, decimal text) directly after
//     "VK brutto" and before the EAN field; hint "Wird bei der Inventur statt EK netto verwendet."; empty = none stored.
//     Out of range or badly formatted values are refused at the field: "Bitte eine Bewertung von 0,00 bis 99.999,99 € eingeben."
//     Create and edit send `valuation` as a number (or omit it / send null when empty); edit uses PUT with If-Match.
//   - Details page (`ArticleDetailsPage`): group "Preise" lists "Bewertung" next to EK netto and VK brutto ("4,50 €", or "–"
//     when none is stored).
//   - History (`articleHistory.ts`): a changed valuation is labelled "Bewertung" ("Bewertung: 4,00 € → 4,50 €" style line).
// No new API beyond the existing form and details components; the field is part of ArticleInput.valuation (ArticleInput.cs).

import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { formatEuro } from "../../../src/sections/articles/formatEuro";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, at, json, renderAt } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

const ID = "0195f6a0-0000-7000-8000-000000000001";
const LIST = "/artikelverwaltung/artikel";
const NEW = `${LIST}/neu`;
const DETAILS = `${LIST}/${ID}`;
const EDIT = `${DETAILS}/bearbeiten`;
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";
const WEIHNACHTEN = "00000000-0000-0000-0000-0000000000c1";
const base = "http://localhost";

const account = {
  id: "00000000-0000-0000-0000-0000000000b1",
  accountNumber: 4020,
  name: "Erlöse 20 %",
  isActive: true,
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
];

const categories = [
  {
    id: WEIHNACHTEN,
    name: "Weihnachten",
    displayName: "Weihnachten",
    parentId: null,
    proceedsAccount: account,
    isActive: true,
    isLeaf: false,
    subcategoryCount: 1,
    activeArticleCount: 0,
    etag: '"c0"',
  },
  {
    id: KERZEN,
    name: "Kerzen",
    displayName: "Weihnachten | Kerzen",
    parentId: WEIHNACHTEN,
    proceedsAccount: account,
    isActive: true,
    isLeaf: true,
    subcategoryCount: 0,
    activeArticleCount: 0,
    etag: '"c2"',
  },
];

const stamp = { at: at(1, 9, 0), by: "Erika Muster" };

/** The stored article as the edit form and the details page read it; `valuation` null when none is stored. */
const stored = (valuation: number | null) => ({
  id: ID,
  name: "Stumpenkerze rot",
  manufacturerNumber: "HK-1042",
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Weihnachten | Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  valuation,
  isActive: true,
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  eans: [],
  etag: '"2"',
  created: stamp,
  lastChanged: stamp,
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

/** The request of this method to this path, as fetch saw it (undefined when none was sent). */
function sent(method: string, path: string): RequestInit | undefined {
  const call = fetchMock.mock.calls.find(
    ([url, init]) => String(url) === path && (init as RequestInit | undefined)?.method === method,
  );
  return call?.[1] as RequestInit | undefined;
}

/** Fake server for the form: reference lists, the article (GET, PUT, POST) and an empty history. */
function serveForm(article: ReturnType<typeof stored> | null = null) {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const { pathname } = new URL(url, base);
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (url === `/api/articles/${ID}/history`) return Promise.resolve(json(200, []));
    if (url === "/api/articles" && init?.method === "POST")
      return Promise.resolve(json(201, stored(4.5), { ETag: '"1"' }));
    if (url === `/api/articles/${ID}` && init?.method === "PUT")
      return Promise.resolve(json(200, stored(5), { ETag: '"3"' }));
    if (url === `/api/articles/${ID}` && article)
      return Promise.resolve(json(200, article, { ETag: article.etag }));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** Fake server for the details page: the article and its history. */
function serveDetails(valuation: number | null, history: unknown[] = []) {
  fetchMock.mockImplementation((url: string) => {
    if (url === `/api/articles/${ID}`) return Promise.resolve(json(200, stored(valuation)));
    if (url === `/api/articles/${ID}/history`) return Promise.resolve(json(200, history));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const valuationField = () => screen.getByRole<HTMLInputElement>("textbox", { name: "Bewertung" });
const sellingField = () => screen.getByRole("textbox", { name: "VK brutto" });
const buyingField = () => screen.getByRole("textbox", { name: "EK netto" });
const nameField = () => screen.getByRole("textbox", { name: "Name" });
const vendorSelect = () => screen.getByRole("combobox", { name: /^Lieferant/ });
const categorySelect = () => screen.getByRole("combobox", { name: /^Kategorie/ });
const saveButton = () => screen.getByRole("button", { name: "Speichern" });

async function choose(select: HTMLElement, option: string) {
  await waitFor(async () => expect(await optionTextsOf(select)).toContain(option));
  await chooseOption(select, option);
}

/** The text of the field's aria-describedby targets (hint and error). */
function description(field: HTMLElement): string {
  return (field.getAttribute("aria-describedby") ?? "")
    .split(/\s+/)
    .filter(Boolean)
    .map((id) => document.getElementById(id)?.textContent ?? "")
    .join(" ");
}

beforeEach(() => {
  setViewport(false);
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Article form: Bewertung (feature 006)", () => {
  it("places the optional Bewertung field after VK brutto, with its hint", async () => {
    serveForm();
    renderAt(NEW, admin);
    await screen.findByRole("heading", { level: 1, name: "Neuer Artikel" });
    expect(valuationField().value).toBe("");

    expect(valuationField()).toBeTruthy();
    expect(valuationField().getAttribute("inputmode")).toBe("decimal");
    expect(description(valuationField())).toContain(
      "Wird bei der Inventur statt EK netto verwendet.",
    );
    // DOM order: VK brutto, then Bewertung, then the EAN field.
    const sellingBeforeValuation =
      sellingField().compareDocumentPosition(valuationField()) & Node.DOCUMENT_POSITION_FOLLOWING;
    expect(sellingBeforeValuation).toBeTruthy();
    const eanField = screen.getByRole("textbox", { name: /EAN/ });
    expect(
      valuationField().compareDocumentPosition(eanField) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("creates without a Bewertung when the field stays empty", async () => {
    const user = userEvent.setup();
    serveForm();
    renderAt(NEW, admin);
    await screen.findByRole("heading", { level: 1, name: "Neuer Artikel" });
    expect(valuationField().value).toBe("");
    await choose(vendorSelect(), "Dekowelt");
    await choose(categorySelect(), "Weihnachten | Kerzen");
    await user.type(nameField(), "Stumpenkerze rot");
    await user.type(buyingField(), "3,98");
    await user.click(saveButton());

    await waitFor(() => expect(sent("POST", "/api/articles")).toBeDefined());
    const body = JSON.parse(String(sent("POST", "/api/articles")?.body));
    expect(body.valuation ?? null).toBeNull();
  });

  it("creates with the typed Bewertung as a number", async () => {
    const user = userEvent.setup();
    serveForm();
    renderAt(NEW, admin);
    await screen.findByRole("heading", { level: 1, name: "Neuer Artikel" });
    expect(valuationField().value).toBe("");
    await choose(vendorSelect(), "Dekowelt");
    await choose(categorySelect(), "Weihnachten | Kerzen");
    await user.type(nameField(), "Stumpenkerze rot");
    await user.type(buyingField(), "3,98");
    await user.type(valuationField(), "4,50");
    await user.click(saveButton());

    await waitFor(() => expect(sent("POST", "/api/articles")).toBeDefined());
    const body = JSON.parse(String(sent("POST", "/api/articles")?.body));
    expect(body.valuation).toBe(4.5);
  });

  it("refuses a Bewertung out of range at the field and sends nothing", async () => {
    const user = userEvent.setup();
    serveForm();
    renderAt(NEW, admin);
    await screen.findByRole("heading", { level: 1, name: "Neuer Artikel" });
    expect(valuationField().value).toBe("");
    await choose(vendorSelect(), "Dekowelt");
    await choose(categorySelect(), "Weihnachten | Kerzen");
    await user.type(nameField(), "Stumpenkerze rot");
    await user.type(buyingField(), "3,98");
    await user.type(valuationField(), "100000");
    await user.click(saveButton());

    expect(
      await screen.findByText("Bitte eine Bewertung von 0,00 bis 99.999,99 € eingeben."),
    ).toBeTruthy();
    expect(valuationField().getAttribute("aria-invalid")).toBe("true");
    expect(sent("POST", "/api/articles")).toBeUndefined();
  });

  it("shows the stored Bewertung in the edit form and an empty field when none is stored", async () => {
    serveForm(stored(4.5));
    renderAt(EDIT, admin);
    await waitFor(() => expect(valuationField()).toHaveProperty("value", "4,50"));
  });

  it("saves a changed Bewertung with PUT and If-Match", async () => {
    const user = userEvent.setup();
    serveForm(stored(null));
    renderAt(EDIT, admin);
    await waitFor(() => expect(valuationField()).toHaveProperty("value", ""));
    await user.type(valuationField(), "5");
    await user.click(saveButton());

    await waitFor(() => expect(sent("PUT", `/api/articles/${ID}`)).toBeDefined());
    const put = sent("PUT", `/api/articles/${ID}`)!;
    expect(JSON.parse(String(put.body)).valuation).toBe(5);
    expect(new Headers(put.headers).get("If-Match")).toBe('"2"');
  });
});

describe("Article details: Bewertung (feature 006)", () => {
  it("lists the Bewertung in the Preise group next to EK netto and VK brutto", async () => {
    serveDetails(4.5);
    renderAt(DETAILS, viewer);
    const prices = (await screen.findByRole("heading", { level: 2, name: "Preise" })).closest(
      "section",
    )!;
    const term = within(prices).getByText("Bewertung", { selector: "dt" });
    expect(term.nextElementSibling?.textContent).toContain(formatEuro(4.5));
    expect(within(prices).getByText("EK netto", { selector: "dt" })).toBeTruthy();
    expect(within(prices).getByText("VK brutto", { selector: "dt" })).toBeTruthy();
  });

  it("shows a dash for the Bewertung when none is stored", async () => {
    serveDetails(null);
    renderAt(DETAILS, viewer);
    const prices = (await screen.findByRole("heading", { level: 2, name: "Preise" })).closest(
      "section",
    )!;
    const term = within(prices).getByText("Bewertung", { selector: "dt" });
    expect(term.nextElementSibling?.textContent).toContain("–");
  });

  it("labels a changed valuation in the history as Bewertung", async () => {
    const user = userEvent.setup();
    serveDetails(4.5, [
      {
        id: 2,
        event: "Changed",
        occurredAt: at(4, 14, 5),
        by: "Max Beispiel",
        changes: [{ field: "valuation", old: 4, new: 4.5 }],
      },
    ]);
    renderAt(DETAILS, viewer);
    await user.click(await screen.findByRole("button", { name: "Verlauf" }));
    expect(await screen.findByText("Bewertung:")).toBeTruthy();
  });
});
