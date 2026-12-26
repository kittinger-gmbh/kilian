import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { at, json, renderAt, text } from "../detailsTestUtils";

// Feature 017 (FR-011): a commission article without a stored selling price reads "freier Preis" wherever the selling price
// is shown; a missing buying price is "–". No view shows "0,00 €" for a missing price.

const id = "0195f6a0-0000-7000-8000-000000000001";
const article = {
  id,
  name: "Karten, freier Preis",
  manufacturerNumber: null,
  vendor: { id: "v1", name: "Atelier", isActive: true },
  category: { id: "k1", displayName: "Kommissionsware | Karten", isActive: true },
  isCommission: true,
  buyingPrice: null,
  sellingPrice: null,
  valuation: null,
  isActive: true,
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  eans: [],
  etag: '"1"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Erika Muster" },
};
const history = [
  {
    id: 2,
    event: "Changed",
    occurredAt: at(4, 14, 5),
    by: "Erika Muster",
    changes: [
      { field: "buyingPrice", old: 1.5, new: null },
      { field: "sellingPrice", old: 3.5, new: null },
    ],
  },
  {
    id: 1,
    event: "Changed",
    occurredAt: at(2, 10, 0),
    by: "Erika Muster",
    changes: [{ field: "sellingPrice", old: null, new: 3.5 }],
  },
];
const page = {
  items: [article],
  page: 1,
  pageSize: 50,
  pageCount: 1,
  matchCount: 1,
  totalCount: 1,
};

const fetchMock = vi.fn();

function serve() {
  fetchMock.mockImplementation((input: RequestInfo | URL) => {
    const url = new URL(String(input), "http://localhost").pathname;
    if (url === "/api/articles") return Promise.resolve(json(200, page));
    if (url === `/api/articles/${id}`) return Promise.resolve(json(200, article, { ETag: '"1"' }));
    if (url === `/api/articles/${id}/history`) return Promise.resolve(json(200, history));
    return Promise.resolve(json(200, []));
  });
}

const cellOf = (row: HTMLElement, label: string) =>
  row.querySelector<HTMLElement>(`[data-label="${label}"]`)!;

describe("prices of a commission article without stored prices", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("reads freier Preis in the article list", async () => {
    renderAt("/artikel");
    const row = await screen.findByRole("row", { name: /Karten, freier Preis/ });

    expect(text(cellOf(row, t("articles.column.sellingPrice")))).toBe("freier Preis");
    expect(document.body.textContent).not.toContain("0,00");
  });

  it("reads freier Preis and a dash for the buying price in the search results", async () => {
    renderAt("/artikel/suche?name=Karten&run=1");
    const row = await screen.findByRole("row", { name: /Karten, freier Preis/ });

    expect(text(cellOf(row, t("articles.column.sellingPrice")))).toBe("freier Preis");
    expect(text(cellOf(row, t("articles.column.buyingPrice")))).toBe("–");
    expect(document.body.textContent).not.toContain("0,00");
  });

  it("reads freier Preis and a dash on the details page and in the history", async () => {
    renderAt(`/artikel/${id}`);
    await screen.findByRole("heading", { level: 1, name: article.name });
    const detail = (label: string) =>
      text(screen.getByText(label, { selector: "dt" }).nextElementSibling!);
    expect(detail(t("articles.form.sellingPrice"))).toBe("freier Preis");
    expect(detail(t("articles.form.buyingPrice"))).toBe("–");

    await userEvent.click(screen.getByRole("button", { name: t("common.history.title") }));
    const entries = await within(
      screen.getByRole("heading", { name: t("common.history.title") }).parentElement!,
    ).findAllByRole("listitem");
    expect(text(entries[0]!)).toContain("EK netto: 1,50 € → –");
    expect(text(entries[0]!)).toContain("VK brutto: 3,50 € → freier Preis");
    expect(text(entries[1]!)).toContain("VK brutto: freier Preis → 3,50 €");
    expect(document.body.textContent).not.toContain("0,00");
  });
});
