import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { admin, at, json, plainUser, renderAt, text } from "../detailsTestUtils";

// Contract (specs/004-article-management/contracts/ui-routes.md, "Article details"; research R10):
//   - /artikelverwaltung/artikel/:id (permission `articles.view`), read-only (actions come in US4).
//   - Back link "Zurück" to the list; h1 with the name and the badge "Deaktiviert" when inactive.
//   - Data block in labelled groups (feature 005, change plan C8; each an h2 over a <dl>): "Artikel" (Lieferant (link for
//     `vendors.manage`, else text, "(deaktiviert)" when so), Herstellerartikelnummer ("—" when none), Kategorie (link for
//     `categories.manage`, else text, "(deaktiviert)" when so), Status), "Preise" (EK netto, VK brutto in euro format "3,98 €"),
//     "EANs" (the EANs as printed, "Keine." when there are none).
//   - Group "Angelegt und zuletzt geändert" with the stamps, names included for everyone.
//   - Collapsible h2 "Verlauf" (collapsed on opening, `HistoryList`, loaded on page load, one line per changed field).
//   - Browser title "{name} – KILIAN"; 404 shows the gone text with the back link; errors offer retry.

const id = "0195f6a0-0000-7000-8000-000000000001";
const vendorId = "00000000-0000-0000-0000-0000000000a1";
const categoryId = "00000000-0000-0000-0000-0000000000c2";

const article = {
  id,
  name: "Stumpenkerze rot",
  manufacturerNumber: "HK-1042",
  vendor: { id: vendorId, name: "Dekowelt", isActive: true },
  category: { id: categoryId, displayName: "Weihnachten | Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  isActive: true,
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  eans: [{ ean: "4006381333931", isCustom: false }],
  etag: '"2"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
};

const history = [
  {
    id: 2,
    event: "Changed",
    occurredAt: at(4, 14, 5),
    by: "Max Beispiel",
    changes: [{ field: "sellingPrice", old: 9.9, new: 10 }],
  },
  {
    id: 1,
    event: "Created",
    occurredAt: at(1, 9, 0),
    by: "Erika Muster",
    changes: [
      { field: "name", old: null, new: "Stumpenkerze rot" },
      { field: "vendor", old: null, new: { id: vendorId, name: "Dekowelt" } },
      {
        field: "category",
        old: null,
        new: { id: categoryId, displayName: "Weihnachten | Kerzen" },
      },
      { field: "buyingPrice", old: null, new: 3.98 },
      { field: "sellingPrice", old: null, new: 10 },
      { field: "isActive", old: null, new: true },
    ],
  },
];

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
const json200 = (body: unknown) => json(200, body, { ETag: '"2"' });
const articleCalls = () =>
  fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/articles"));
const path = `/artikelverwaltung/artikel/${id}`;

/** The <dd> that belongs to a <dt> label of the data block. */
const detail = (label: string) =>
  screen.getByText(label, { selector: "dt" }).nextElementSibling as HTMLElement;

function serve(
  overrides: {
    article?: unknown;
    detail?: () => Response;
    history?: () => Response;
  } = {},
) {
  fetchMock.mockImplementation((url: string) => {
    if (url === `/api/articles/${id}`)
      return Promise.resolve(overrides.detail?.() ?? json200(overrides.article ?? article));
    if (url === `/api/articles/${id}/history`)
      return Promise.resolve(overrides.history?.() ?? json(200, history));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

describe("Article details page (US1)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows the name, the groups of the data block, the stamps and the history", async () => {
    serve();
    renderAt(path);

    expect(await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" })).toBeTruthy();
    // The name is the title only (guidelines 3a), not a term of the "Artikel" group.
    expect(screen.getAllByRole("term").map(text)).toEqual([
      t("articles.form.vendor"),
      t("articles.details.manufacturerNumber"),
      t("articles.form.category"),
      t("common.status"),
      t("articles.form.buyingPrice"),
      t("articles.form.sellingPrice"),
      t("articles.form.valuation"),
      t("common.details.created"),
      t("common.details.lastChanged"),
    ]);
    expect(screen.getAllByRole("definition").map(text)).toEqual([
      "Dekowelt",
      "HK-1042",
      "Weihnachten | Kerzen",
      t("common.status.active"),
      "3,98 €",
      "10,00 €",
      t("articles.details.noValuation"),
      "01.03.2026, 09:00 von Erika Muster",
      "04.03.2026, 14:05 von Max Beispiel",
    ]);
    // The groups, the stock and the history are the h2s; the stamps are a labelled group without a heading.
    expect(screen.getAllByRole("heading", { level: 2 }).map(text)).toEqual([
      t("articles.details.group.article"),
      t("articles.details.group.prices"),
      t("articles.ean.label"),
      t("articles.details.stock"),
      t("common.history.title"),
    ]);
    const groupOf = (title: string) =>
      screen.getByRole("heading", { level: 2, name: title }).closest("section")!;
    expect(
      within(groupOf(t("articles.details.group.article")))
        .getAllByRole("term")
        .map(text),
    ).toEqual([
      t("articles.form.vendor"),
      t("articles.details.manufacturerNumber"),
      t("articles.form.category"),
      t("common.status"),
    ]);
    expect(
      within(groupOf(t("articles.details.group.prices")))
        .getAllByRole("term")
        .map(text),
    ).toEqual([
      t("articles.form.buyingPrice"),
      t("articles.form.sellingPrice"),
      t("articles.form.valuation"),
    ]);
    expect(
      within(groupOf(t("articles.ean.label")))
        .getAllByRole("listitem")
        .map(text),
    ).toEqual(["4 006381 333931"]);
    const stamps = screen.getByRole("group", { name: t("common.details.stamps") });
    const historyHeading = screen.getByRole("heading", {
      level: 2,
      name: t("common.history.title"),
    });
    // The groups come first, then the stamps, the stock and the history.
    const prices = groupOf(t("articles.details.group.prices"));
    expect(prices.compareDocumentPosition(stamps) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(
      stamps.compareDocumentPosition(historyHeading) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    const stock = screen.getByRole("heading", { level: 2, name: t("articles.details.stock") });
    expect(stamps.compareDocumentPosition(stock) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();

    // The history is collapsed on opening, but read with the page.
    const toggle = screen.getByRole("button", { name: t("common.history.title") });
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    await waitFor(() =>
      expect(articleCalls().filter(([url]) => url === `/api/articles/${id}/history`)).toHaveLength(
        1,
      ),
    );
    await userEvent.click(toggle);
    expect(toggle.getAttribute("aria-expanded")).toBe("true");
    const rows = await within(historyHeading.closest("section")!).findAllByRole("listitem");
    expect(rows.map((row) => Array.from(row.children).map(text))).toEqual([
      ["04.03.2026, 14:05 · Geändert von Max Beispiel", "VK brutto: 9,90 € → 10,00 €"],
      [
        "01.03.2026, 09:00 · Angelegt von Erika Muster",
        "Name: Stumpenkerze rot",
        "Lieferant: Dekowelt",
        "Kategorie: Weihnachten | Kerzen",
        "EK netto: 3,98 €",
        "VK brutto: 10,00 €",
        "Status: Aktiv",
      ],
    ]);
    expect(articleCalls().filter(([url]) => url === `/api/articles/${id}/history`)).toHaveLength(1);
    await waitFor(() => expect(document.title).toBe("Stumpenkerze rot – KILIAN"));
    expect(screen.getByRole("link", { name: t("common.back") }).getAttribute("href")).toBe(
      "/artikelverwaltung/artikel",
    );
  });

  it("shows a dash when the article has no manufacturer number, and no article number", async () => {
    serve({ article: { ...article, manufacturerNumber: null } });
    renderAt(path);

    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });
    const terms = screen.getAllByRole("term").map(text);
    expect(terms).not.toContain("Artikelnummer");
    expect(text(detail(t("articles.details.manufacturerNumber")))).toBe("—");
  });

  it("links the vendor and the category for Admins", async () => {
    serve();
    renderAt(path);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });

    expect(
      within(detail(t("articles.form.vendor")))
        .getByRole("link", { name: "Dekowelt" })
        .getAttribute("href"),
    ).toBe(`/admin/lieferanten/${vendorId}`);
    expect(
      within(detail(t("articles.form.category")))
        .getByRole("link", { name: "Weihnachten | Kerzen" })
        .getAttribute("href"),
    ).toBe(`/admin/kategorien/${categoryId}`);
  });

  it("shows the vendor and the category as text for a user without the master data permissions", async () => {
    serve();
    renderAt(path, viewer);

    expect(await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" })).toBeTruthy();
    expect(text(detail(t("articles.form.vendor")))).toBe("Dekowelt");
    expect(text(detail(t("articles.form.category")))).toBe("Weihnachten | Kerzen");
    expect(within(detail(t("articles.form.vendor"))).queryByRole("link")).toBeNull();
    expect(within(detail(t("articles.form.category"))).queryByRole("link")).toBeNull();
  });

  it("marks a deactivated article with a badge in the heading and in the status", async () => {
    serve({ article: { ...article, isActive: false } });
    renderAt(path);

    const h1 = await screen.findByRole("heading", { level: 1, name: /Stumpenkerze rot/ });
    expect(text(h1)).toBe(`Stumpenkerze rot ${t("common.status.inactive")}`);
    expect(text(detail(t("common.status")))).toBe(t("common.status.inactive"));
  });

  it("marks a deactivated vendor and a deactivated category with '(deaktiviert)'", async () => {
    serve({
      article: {
        ...article,
        vendor: { ...article.vendor, isActive: false },
        category: { ...article.category, isActive: false },
      },
    });
    renderAt(path);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });

    expect(text(detail(t("articles.form.vendor")))).toBe("Dekowelt (deaktiviert)");
    expect(text(detail(t("articles.form.category")))).toBe("Weihnachten | Kerzen (deaktiviert)");
  });

  it("shows 'Keine.' for an article without EANs", async () => {
    serve({ article: { ...article, eans: [] } });
    renderAt(path);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });

    const group = screen
      .getByRole("heading", { level: 2, name: t("articles.ean.label") })
      .closest("section")!;
    expect(within(group).getByText(t("common.none"))).toBeTruthy();
    expect(within(group).queryByRole("listitem")).toBeNull();
  });

  it("shows the loading text first", async () => {
    serve();
    renderAt(path);
    expect(screen.getByText(t("loading"))).toBeTruthy();
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });
  });

  it("shows the gone message with the back link to the list on 404", async () => {
    serve({ detail: () => new Response(null, { status: 404 }) });
    renderAt(path);

    expect(await screen.findByText("Diesen Artikel gibt es nicht mehr.")).toBeTruthy();
    expect(screen.getByRole("link", { name: t("common.back") }).getAttribute("href")).toBe(
      "/artikelverwaltung/artikel",
    );
    expect(screen.queryByRole("term")).toBeNull();
  });

  it("shows a load error and loads again on 'Erneut versuchen'", async () => {
    let first = true;
    serve({
      detail: () => {
        if (first) {
          first = false;
          throw new TypeError("offline");
        }
        return json200(article);
      },
    });
    renderAt(path);

    await userEvent.click(await screen.findByRole("button", { name: t("error.retry") }));
    expect(await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" })).toBeTruthy();
  });

  it("keeps the details when only the history fails and retries it", async () => {
    let first = true;
    serve({
      history: () => {
        if (first) {
          first = false;
          return new Response(null, { status: 500 });
        }
        return json(200, history);
      },
    });
    renderAt(path);

    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });
    await userEvent.click(await screen.findByRole("button", { name: t("common.history.title") }));
    expect(await screen.findByText(t("common.history.loadFailed"))).toBeTruthy();
    await userEvent.click(screen.getByRole("button", { name: t("error.retry") }));
    const section = screen
      .getByRole("heading", { level: 2, name: t("common.history.title") })
      .closest("section")!;
    await waitFor(() => expect(within(section).getAllByRole("listitem")).toHaveLength(2));
  });

  it("shows the forbidden page for a user without articles.view and sends no article request", async () => {
    serve();
    renderAt(path, plainUser);

    expect(await screen.findByText(t("error.forbidden.title"))).toBeTruthy();
    expect(articleCalls()).toHaveLength(0);
  });

  it("has no axe violations (details)", async () => {
    serve();
    renderAt(path);
    await userEvent.click(await screen.findByRole("button", { name: t("common.history.title") }));
    // "Angelegt" is also a data label, so wait for the history rows instead.
    await waitFor(() => expect(screen.getAllByRole("listitem").length).toBeGreaterThan(2));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations in the gone state", async () => {
    serve({ detail: () => new Response(null, { status: 404 }) });
    renderAt(path);
    await screen.findByText("Diesen Artikel gibt es nicht mehr.");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
