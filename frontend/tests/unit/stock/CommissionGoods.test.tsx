import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { t } from "../../../src/i18n/de";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { ArticleLookupField } from "../../../src/sections/stock/ArticleLookupField";
import type { ArticleLookupResult, LookupArticle } from "../../../src/sections/stock/types";
import { admin, at, json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";
import { CANDLE, CANDLE_EAN } from "./lookupFixtures";

// Feature 017 (Kommissionsware), US4, FR-015 and FR-016, research R7; contracts/ui-routes.md "Lager, Inventur, Etiketten":
//   - a commission article is refused in the movement editors' lookup: "„{name}“ ist Kommissionsware und hat keinen Bestand."
//     (inline alert, nothing added); in a text search it is not offered in the preview.
//   - a movement line with hasStock false (a sale of a commission article) shows "ohne Bestand" in place of the stock columns
//     and keeps its count.

const CARDS: LookupArticle = {
  ...CANDLE,
  id: "0195f6a0-0000-7000-8000-0000000000a5",
  name: "Karten, freier Preis",
  manufacturerNumber: null,
  categoryDisplayName: "Kommissionsware | Karten",
  eans: [CANDLE_EAN],
  mainEan: CANDLE_EAN,
  sellingPrice: null,
  stockTotal: 0,
  isCommission: true,
  stockAtLocation: 0,
};

const renderField = (onLookup: (input: string) => Promise<ArticleLookupResult>) => {
  const onAdd = vi.fn();
  render(<ArticleLookupField onLookup={onLookup} onAdd={onAdd} stockOf="total" />);
  return { input: screen.getByRole("textbox"), onAdd };
};

describe("Kommissionsware in the movement editors' lookup (US4, FR-016)", () => {
  it("an EAN hit of a commission article is refused inline and not added", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
      kind: "ean",
      match: CARDS,
    }));
    const { input, onAdd } = renderField(onLookup);

    await userEvent.type(input, `${CANDLE_EAN}{Enter}`);

    expect((await screen.findByRole("alert")).textContent).toBe(
      t("stock.lookup.commission", { name: CARDS.name }),
    );
    expect(onAdd).not.toHaveBeenCalled();
  });

  it("a text search does not offer commission articles in the preview", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
      kind: "text",
      matches: [CANDLE, CARDS],
      matchCount: 2,
    }));
    const { input } = renderField(onLookup);

    await userEvent.type(input, "Karten{Enter}");

    const dialog = await screen.findByRole("dialog", {
      name: t("stock.preview.title", { input: "Karten" }),
    });
    expect(within(dialog).getByText(CANDLE.name)).toBeTruthy();
    expect(within(dialog).queryByText(CARDS.name)).toBeNull();
  });

  it("a text search with only commission articles says so instead of opening the preview", async () => {
    const onLookup = vi.fn(async (): Promise<ArticleLookupResult> => ({
      kind: "text",
      matches: [CARDS],
      matchCount: 1,
    }));
    const { input, onAdd } = renderField(onLookup);

    await userEvent.type(input, "Karten{Enter}");

    expect((await screen.findByRole("alert")).textContent).toBe(
      t("stock.lookup.commission", { name: CARDS.name }),
    );
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(onAdd).not.toHaveBeenCalled();
  });
});

describe("Movement line without stock (US4, FR-015, FR-019)", () => {
  const user: CurrentUser = {
    ...admin,
    role: "User",
    permissions: ["sections.start.view", "stockMovements.view"] as CurrentUser["permissions"],
  };
  const SALE = "0195f6a0-0000-7000-8000-0000000000e1";
  const REGAL = "00000000-0000-0000-0000-0000000000e1";
  const stamp = { at: at(1, 9, 0), by: "Erika Muster" };

  let fetchMock: ReturnType<typeof vi.fn>;
  beforeEach(() => {
    setViewport(false);
    fetchMock = vi.fn((url: string) => {
      const path = url.split("?")[0] ?? url;
      if (path === `/api/stock-movements/${SALE}`) {
        return Promise.resolve(
          json(
            200,
            {
              id: SALE,
              type: "sale",
              status: "finalized",
              reason: null,
              revertedBy: null,
              lines: [
                {
                  id: "0195f6a0-0000-7000-8000-0000000000f1",
                  article: { id: CARDS.id, name: CARDS.name, isActive: true, mainEan: CANDLE_EAN },
                  articleName: CARDS.name,
                  hasStock: false,
                  quantity: 3,
                },
                {
                  id: "0195f6a0-0000-7000-8000-0000000000f2",
                  article: {
                    id: CANDLE.id,
                    name: CANDLE.name,
                    isActive: true,
                    mainEan: CANDLE_EAN,
                  },
                  articleName: CANDLE.name,
                  hasStock: true,
                  location: { id: REGAL, name: "Regal", isActive: true },
                  quantity: -1,
                  baseStock: 4,
                },
              ],
              created: stamp,
              lastChanged: stamp,
              finalized: stamp,
              etag: '"s1"',
            },
            { ETag: '"s1"' },
          ),
        );
      }
      if (path.endsWith("/history")) return Promise.resolve(json(200, []));
      return Promise.resolve(new Response(null, { status: 404 }));
    });
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("a commission line says ohne Bestand and keeps its count, without stock figures", async () => {
    renderAt(`/start/lagerbewegungen/${SALE}`, user);

    const row = (await screen.findByRole("row", { name: new RegExp(CARDS.name) })) as HTMLElement;
    expect(text(row)).toContain(t("stock.lines.withoutStock"));
    expect(text(row)).toContain("3");
    expect(text(row)).not.toContain("+3");

    const stockRow = screen.getByRole("row", { name: new RegExp(CANDLE.name) }) as HTMLElement;
    expect(text(stockRow)).not.toContain(t("stock.lines.withoutStock"));
    expect(text(stockRow)).toContain("Regal");
  });
});
