// Feature 017, US3: the price dialog on the sales screen for button, scan and advanced search, the basket line of an
// entered price and its correction (specs/017-kommissionsware/contracts/ui-routes.md "Kassa").
import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import type { PosArticle } from "../../../src/sections/pos/types";
import {
  CATEGORY_ID,
  EAN_UNBEKANNT,
  KERZE,
  REGISTER_ID,
  eur,
  json,
  renderRoutes,
  saleRequests,
  servePos,
  setLayout,
} from "./posTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";
const FREE_NAME = "Karten, freier Preis";
const PRICED_NAME = "Karten 3,50 €";
const EAN_PRICED = "4012345678901";

const article = (id: string, name: string, sellingPrice: number | null): PosArticle => ({
  ...KERZE,
  id,
  name,
  eans: [],
  mainEan: null,
  sellingPrice,
  isCommission: true,
});
const FREE = article("0195f6a0-0000-7000-8000-00000000f102", FREE_NAME, null);
const PRICED = article("0195f6a0-0000-7000-8000-00000000f101", PRICED_NAME, 3.5);
const NORMAL_WITHOUT_PRICE: PosArticle = {
  ...KERZE,
  name: "Kerze ohne Preis",
  sellingPrice: null,
  isCommission: false,
};

const GROUPS = [
  {
    id: "00000000-0000-0000-0000-00000000f001",
    name: "Karten",
    articles: [PRICED, FREE].map((item) => ({
      id: item.id,
      name: item.name,
      sellingPrice: item.sellingPrice,
      customerDiscountEligible: true,
    })),
  },
];

const searchRow = (item: PosArticle) => ({
  id: item.id,
  name: item.name,
  manufacturerNumber: null,
  vendor: item.vendor,
  category: { id: CATEGORY_ID, displayName: "Kommissionsware / Karten", isActive: true },
  buyingPrice: null,
  sellingPrice: item.sellingPrice,
  isActive: true,
  isCommission: item.isCommission,
  customerDiscountEligible: true,
  stockTotal: null,
  etag: '"a1"',
});

/** The point-of-sale fake plus the commission list, a lookup by EAN and the search rows of these articles. */
function serve(lookup: Record<string, PosArticle> = {}) {
  setLayout(false);
  const base = servePos();
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const parsed = new URL(url, "http://localhost");
    if (parsed.pathname === "/api/pos/commission-articles") {
      return Promise.resolve(json(200, GROUPS));
    }
    if (parsed.pathname === "/api/articles/lookup") {
      const match = lookup[parsed.searchParams.get("input") ?? ""];
      return Promise.resolve(json(200, { kind: "ean", match }));
    }
    if (parsed.pathname === "/api/articles" && (init?.method ?? "GET") === "GET") {
      const items = [FREE, PRICED].map(searchRow);
      return Promise.resolve(
        json(200, { items, page: 1, pageSize: 50, pageCount: 1, matchCount: 2, totalCount: 2 }),
      );
    }
    return base(url, init);
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

async function openSale(lookup?: Record<string, PosArticle>) {
  const fetchMock = serve(lookup);
  const user = userEvent.setup();
  renderRoutes(
    [
      {
        path: "/kassa/:id",
        element: (
          <main>
            <SalePage />
          </main>
        ),
      },
    ],
    `/kassa/${REGISTER_ID}`,
  );
  await screen.findByRole("textbox", { name: SCAN_LABEL });
  return { user, fetchMock };
}

const scanField = () => screen.getByRole("textbox", { name: SCAN_LABEL });
const lines = () => screen.queryAllByTestId("basket-line");
const priceDialog = () => screen.getByRole("dialog", { name: "Preis eingeben" });
const noPriceDialog = () =>
  expect(screen.queryByRole("dialog", { name: "Preis eingeben" })).toBeNull();
const priceField = () =>
  screen.getByRole("textbox", { name: "Preis (brutto)" }) as HTMLInputElement;
const priceButton = (value: number) =>
  screen.getByRole("button", { name: `Preis ändern: ${eur(value)}` });
const countButton = (name: string, count: number) =>
  screen.getByRole("button", { name: `Anzahl ${name}: ${count}, ändern` });
const scanFocused = () => waitFor(() => expect(document.activeElement).toBe(scanField()));

/** "Kommissionsware" → "Karten" → plus of the article. */
async function pickWithButton(user: UserEvent, name: string) {
  await user.click(screen.getByRole("button", { name: "Kommissionsware" }));
  await user.click(await screen.findByRole("button", { name: /^Karten\s*2 Artikel$/ }));
  await user.click(screen.getByRole("button", { name: `„${name}“ hinzufügen` }));
}

/** jsdom sends no `cancel` event for Escape, so it is sent as the browser does. */
const escape = (dialog: HTMLElement) =>
  fireEvent(dialog, new Event("cancel", { cancelable: true }));

async function enterPrice(user: UserEvent, text: string) {
  await user.clear(priceField());
  await user.type(priceField(), `${text}{Enter}`);
}

/** Adds "freier Preis" with the button at the typed price and waits until all dialogs are closed. */
async function addFree(user: UserEvent, text: string) {
  await pickWithButton(user, FREE_NAME);
  await enterPrice(user, text);
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("price dialog from the button", () => {
  it("asks over the article list and names the article; cancel shows the list again", async () => {
    const { user } = await openSale();
    await pickWithButton(user, FREE_NAME);

    expect(within(priceDialog()).getByText(FREE_NAME)).toBeTruthy();
    expect(priceField().value).toBe("");
    expect(document.activeElement).toBe(priceField());
    expect(lines()).toHaveLength(0);

    await user.click(within(priceDialog()).getByRole("button", { name: "Abbrechen" }));
    noPriceDialog();
    const list = screen.getByRole("dialog", { name: "Karten" });
    expect(document.activeElement).toBe(
      within(list).getByRole("button", { name: `„${FREE_NAME}“ hinzufügen` }),
    );
    expect(lines()).toHaveLength(0);
  });

  it("adds with the entered price, closes all dialogs and focuses the scan field", async () => {
    const { user } = await openSale();
    await addFree(user, "4,20");
    await scanFocused();
    expect(lines()).toHaveLength(1);
    expect(countButton(FREE_NAME, 1)).toBeTruthy();
    expect(priceButton(4.2)).toBeTruthy();
  });

  it("raises the count at the same price and makes a second line at another one", async () => {
    const { user, fetchMock } = await openSale();
    await addFree(user, "4,20");
    await addFree(user, "4.20");
    expect(lines()).toHaveLength(1);
    expect(countButton(FREE_NAME, 2)).toBeTruthy();
    await addFree(user, "5");
    expect(lines()).toHaveLength(2);
    expect(priceButton(5)).toBeTruthy();

    await user.click(screen.getByRole("button", { name: "Bezahlen" }));
    // Edge case: on the payment screen "Kommissionsware" is as unavailable as the scan field.
    expect(screen.queryByRole("button", { name: "Kommissionsware" })).toBeNull();
    expect(screen.queryByRole("textbox", { name: SCAN_LABEL })).toBeNull();
    await user.click(screen.getByRole("button", { name: "Verkauf abschließen" }));
    await waitFor(() => expect(saleRequests(fetchMock)).toHaveLength(1));
    expect(
      saleRequests(fetchMock)[0]!.lines!.map((line) => [
        line.unitPrice,
        line.count,
        line.priceEntered,
      ]),
    ).toEqual([
      [4.2, 2, true],
      [5, 1, true],
    ]);
  });

  it("adds an article with a stored price without asking; its price is text", async () => {
    const { user } = await openSale();
    await pickWithButton(user, PRICED_NAME);
    noPriceDialog();
    await scanFocused();
    expect(lines()).toHaveLength(1);
    expect(screen.queryByRole("button", { name: /^Preis ändern/ })).toBeNull();
  });
});

describe("price dialog from scan and search", () => {
  it("asks for a scanned article; cancel adds nothing and returns to the scan field", async () => {
    const { user } = await openSale({ [EAN_UNBEKANNT]: FREE });
    await user.type(scanField(), `${EAN_UNBEKANNT}{Enter}`);
    await waitFor(() => expect(priceDialog()).toBeTruthy());
    expect(within(priceDialog()).getByText(FREE_NAME)).toBeTruthy();
    expect(document.activeElement).toBe(priceField());
    escape(priceDialog());
    noPriceDialog();
    await scanFocused();
    expect(lines()).toHaveLength(0);

    await user.type(scanField(), `${EAN_UNBEKANNT}{Enter}`);
    await waitFor(() => expect(priceDialog()).toBeTruthy());
    await enterPrice(user, "4,20");
    noPriceDialog();
    await scanFocused();
    expect(priceButton(4.2)).toBeTruthy();
  });

  it("looks nothing up while the price dialog is open", async () => {
    const { user, fetchMock } = await openSale({ [EAN_UNBEKANNT]: FREE, [EAN_PRICED]: PRICED });
    await user.type(scanField(), `${EAN_UNBEKANNT}{Enter}`);
    await waitFor(() => expect(priceDialog()).toBeTruthy());
    await user.type(scanField(), `${EAN_PRICED}{Enter}`);
    const lookups = fetchMock.mock.calls.filter(([url]) =>
      String(url).includes("/api/articles/lookup"),
    );
    expect(lookups).toHaveLength(1);
    expect(lines()).toHaveLength(0);
  });

  it("asks for an article of the advanced search", async () => {
    const { user } = await openSale();
    await user.click(screen.getByRole("button", { name: "Erweiterte Suche" }));
    const search = screen.getByRole("dialog", { name: "Artikel suchen" });
    await user.click(within(search).getByRole("button", { name: "Suchen" }));
    const row = (await within(search).findByText(FREE_NAME)).closest("tr, li") as HTMLElement;
    await user.click(within(row).getByRole("button", { name: /auswählen/i }));

    await waitFor(() => expect(priceDialog()).toBeTruthy());
    expect(screen.queryByRole("dialog", { name: "Artikel suchen" })).toBeNull();
    expect(document.activeElement).toBe(priceField());
    await enterPrice(user, "4,20");
    await scanFocused();
    expect(priceButton(4.2)).toBeTruthy();
    expect(screen.queryByText(/hat keinen Verkaufspreis/)).toBeNull();
  });

  it("keeps today's message for a normal article without a price", async () => {
    const { user } = await openSale({ [EAN_UNBEKANNT]: NORMAL_WITHOUT_PRICE });
    await user.type(scanField(), `${EAN_UNBEKANNT}{Enter}`);
    expect(
      await screen.findByText(
        "Kerze ohne Preis hat keinen Verkaufspreis und kann nicht verkauft werden.",
      ),
    ).toBeTruthy();
    noPriceDialog();
    expect(lines()).toHaveLength(0);
  });
});

describe("correcting an entered price", () => {
  it("opens with the current price and updates the line and the totals", async () => {
    const { user } = await openSale();
    await addFree(user, "5");
    await user.click(priceButton(5));
    expect(within(priceDialog()).getByText(FREE_NAME)).toBeTruthy();
    expect(priceField().value).toBe("5,00");
    await enterPrice(user, "6");
    noPriceDialog();
    await scanFocused();
    expect(priceButton(6)).toBeTruthy();
    expect(lines()[0]!.textContent).toContain(eur(6));
    expect(lines()[0]!.textContent).not.toContain(eur(5));
    expect(document.body.textContent).not.toContain(eur(5));
  });

  it("returns to the price button on cancel and leaves the line", async () => {
    const { user } = await openSale();
    await addFree(user, "5");
    await user.click(priceButton(5));
    await user.click(within(priceDialog()).getByRole("button", { name: "Abbrechen" }));
    noPriceDialog();
    expect(document.activeElement).toBe(priceButton(5));
  });

  it("refuses a price below the euro discount of the line", async () => {
    const { user } = await openSale();
    await addFree(user, "5");
    await user.click(screen.getByRole("button", { name: `Rabatt ${FREE_NAME}` }));
    const discount = screen.getByRole("dialog", { name: "Rabatt auf Position" });
    await user.click(within(discount).getByRole("button", { name: /^€\s+\S/ }));
    await user.keyboard("3");
    await user.click(screen.getByRole("button", { name: "OK" }));
    await user.click(within(discount).getByRole("button", { name: "Übernehmen" }));

    await user.click(priceButton(5));
    await enterPrice(user, "2,99");
    expect(within(priceDialog()).getByRole("alert").textContent).toBe(
      "Der Preis ist niedriger als der Rabatt dieser Zeile. Bitte zuerst den Rabatt ändern.",
    );
    await enterPrice(user, "3");
    noPriceDialog();
    expect(priceButton(3)).toBeTruthy();
  });
});
