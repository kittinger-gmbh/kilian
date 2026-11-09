import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import { setViewport } from "../shellTestUtils";
import { admin, at, json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Article details page"):
//   - "EANs" group: the main EAN first with the text badge "Haupt-EAN", then the others with "Eigene EAN" as before.
//   - history: field label "Haupt-EAN", e.g. "Haupt-EAN: 4 006381 333931 → 2 100000 000014"; null reads "—".

const id = "0195f6a0-0000-7000-8000-000000000001";
const vendorId = "00000000-0000-0000-0000-0000000000a1";
const categoryId = "00000000-0000-0000-0000-0000000000c2";

const MAIN = "4006381333931";
const CUSTOM = "2100000000014";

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
  // The custom EAN is listed first on purpose: the page shows the main EAN first.
  eans: [
    { ean: CUSTOM, isCustom: true, isMain: false },
    { ean: MAIN, isCustom: false, isMain: true },
  ],
  etag: '"2"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
};

const history = [
  {
    id: 3,
    event: "Changed",
    occurredAt: at(5, 10, 0),
    by: "Max Beispiel",
    changes: [{ field: "mainEan", old: MAIN, new: CUSTOM }],
  },
  {
    id: 2,
    event: "Changed",
    occurredAt: at(4, 14, 5),
    by: "Max Beispiel",
    changes: [{ field: "mainEan", old: CUSTOM, new: null }],
  },
];

const fetchMock = vi.fn();
const json200 = (body: unknown) => json(200, body, { ETag: '"2"' });
const path = `/artikelverwaltung/artikel/${id}`;

function serve(overrides: { article?: unknown } = {}) {
  fetchMock.mockImplementation((url: string) => {
    if (url === `/api/articles/${id}`)
      return Promise.resolve(json200(overrides.article ?? article));
    if (url === `/api/articles/${id}/history`) return Promise.resolve(json(200, history));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const eansGroup = () =>
  screen.getByRole("heading", { level: 2, name: t("articles.ean.label") }).closest("section")!;

describe("Article details page: main EAN (US2)", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("lists the main EAN first with the text badge 'Haupt-EAN', then the others with 'Eigene EAN'", async () => {
    serve();
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });

    const rows = within(eansGroup()).getAllByRole("listitem").map(text);
    expect(rows).toEqual([
      `4 006381 333931 ${t("articles.ean.main.badge")}`,
      `2 100000 000014 ${t("articles.ean.custom")}`,
    ]);
    const mainRow = within(eansGroup()).getAllByRole("listitem")[0]!;
    expect(within(mainRow).getByText(t("articles.ean.main.badge"))).toBeTruthy();
  });

  it("shows the history line for the main EAN with its old and new value, null as a dash", async () => {
    serve();
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });
    await userEvent.click(await screen.findByRole("button", { name: t("common.history.title") }));

    const label = t("common.history.field.label", { field: t("articles.ean.main.label") });
    const lines = (await screen.findAllByText(label)).map((span) => text(span.closest("div")!));
    expect(lines).toEqual([
      "Haupt-EAN: 4 006381 333931 → 2 100000 000014",
      "Haupt-EAN: 2 100000 000014 → —",
    ]);
  });

  it("has no axe violations with the main EAN badge", async () => {
    serve();
    renderAt(path, admin);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });
    // The badge is part of what is checked, so it must be there before axe runs.
    expect(within(eansGroup()).getByText(t("articles.ean.main.badge"))).toBeTruthy();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
