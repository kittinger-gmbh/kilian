// Red until T087 (frontend/src/sections/pos/TransactionDetailsPage.tsx) exists.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Transaction details", openapi `getRegisterTransaction`.
// Title per kind; "Storniert" tag with the link to the cancellation (or "Storno zu Verkauf" on a cancellation); lines table;
// totals; tax table; "Gegeben" and "Rückgeld"; time, person; link to the stock movement.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { TransactionDetailsPage } from "../../../src/sections/pos/TransactionDetailsPage";
import type { RegisterTransactionDetails } from "../../../src/sections/pos/types";
import { REGISTER_ID, cashier, eur, json, renderRoutes } from "./posTestUtils";

const SALE_ID = "0195f6a0-0000-7000-8000-0000000000e2";
const CANCELLATION_ID = "0195f6a0-0000-7000-8000-0000000000e4";
const DEPOSIT_ID = "0195f6a0-0000-7000-8000-0000000000e1";
const MOVEMENT_ID = "0195f6a0-0000-7000-8000-0000000000f1";

const account4020 = {
  id: "acc-4020",
  accountNumber: 4020,
  name: "Kerzen",
  kind: "proceeds" as const,
  isActive: true,
};
const account4010 = {
  id: "acc-4010",
  accountNumber: 4010,
  name: "Bücher",
  kind: "proceeds" as const,
  isActive: true,
};

/** A sale with two lines, one line discount, cash given and a change; not cancelled. */
function sale(patch: Partial<RegisterTransactionDetails> = {}): RegisterTransactionDetails {
  return {
    id: SALE_ID,
    number: 2,
    kind: "sale",
    recordedAt: new Date(2026, 10, 14, 10, 15).toISOString(),
    recordedBy: "Erika Muster",
    amount: 28.2,
    balanceAfter: 128.2,
    reason: null,
    lineCount: 2,
    cancelledBy: null,
    cancels: null,
    register: { id: REGISTER_ID, name: "Kasse 1" },
    businessDay: "2026-11-14",
    lines: [
      {
        position: 1,
        articleId: "a1",
        articleName: "Stumpenkerze rot",
        ean: "4006381333931",
        count: 2,
        unitPrice: 9.9,
        lineDiscount: 1,
        distributedDiscount: 0,
        lineTotal: 18.8,
        taxRate: 20,
        account: account4020,
        lineDiscountSource: "none",
        customerDiscountEligible: true,
      },
      {
        position: 2,
        articleId: "a2",
        articleName: "Kochbuch",
        ean: null,
        count: 1.5,
        unitPrice: 9.9,
        lineDiscount: 0,
        distributedDiscount: 0,
        lineTotal: 14.85,
        taxRate: 10,
        account: account4010,
        lineDiscountSource: "none",
        customerDiscountEligible: true,
      },
    ],
    subtotal: 33.65,
    discount: null,
    total: 33.65,
    taxTotals: [
      { taxRate: 20, gross: 18.8, net: 15.67, tax: 3.13 },
      { taxRate: 10, gross: 14.85, net: 13.5, tax: 1.35 },
    ],
    paymentMethod: "cash",
    given: 50,
    change: 16.35,
    turnoverAfter: 1.5,
    stockMovementId: MOVEMENT_ID,
    ...patch,
  };
}

const cancellation = (): RegisterTransactionDetails => ({
  id: CANCELLATION_ID,
  number: 4,
  kind: "cancellation",
  recordedAt: new Date(2026, 10, 14, 10, 30).toISOString(),
  recordedBy: "Erika Muster",
  amount: -33.65,
  balanceAfter: 94.55,
  reason: null,
  lineCount: 2,
  cancelledBy: null,
  cancels: { id: SALE_ID, number: 2 },
  register: { id: REGISTER_ID, name: "Kasse 1" },
  businessDay: "2026-11-14",
  lines: sale().lines,
  subtotal: 33.65,
  discount: null,
  total: -33.65,
  taxTotals: [],
  paymentMethod: "cash",
  given: null,
  change: null,
  stockMovementId: null,
});

const deposit = (): RegisterTransactionDetails => ({
  id: DEPOSIT_ID,
  number: 1,
  kind: "deposit",
  recordedAt: new Date(2026, 10, 14, 9, 20).toISOString(),
  recordedBy: "Erika Muster",
  amount: 100,
  balanceAfter: 100,
  reason: "Wechselgeld",
  lineCount: null,
  cancelledBy: null,
  cancels: null,
  register: { id: REGISTER_ID, name: "Kasse 1" },
  businessDay: "2026-11-14",
});

/** Serves `GET …/transactions/{id}` for the given transactions; other ids answer 404. */
function serveTransactions(transactions: RegisterTransactionDetails[]) {
  const fetchMock = vi.fn((url: string) => {
    const parsed = new URL(url, "http://localhost");
    const id = parsed.pathname.split("/").pop() ?? "";
    const found = transactions.find((transaction) => transaction.id === id);
    if (parsed.pathname.includes("/transactions/") && found) {
      return Promise.resolve(json(200, found));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

const routes = [
  {
    path: "/kassa/:id/buchungen/:transactionId",
    element: (
      <main>
        <TransactionDetailsPage />
      </main>
    ),
  },
  { path: "/kassa/:id/tagesabschluss", element: <main>Übersicht</main> },
];

function open(transactionId: string, transactions: RegisterTransactionDetails[]) {
  serveTransactions(transactions);
  renderRoutes(routes, `/kassa/${REGISTER_ID}/buchungen/${transactionId}`, cashier);
}

const figure = (label: string) => {
  const term = screen.getByText(label, { selector: "dt" });
  return term.parentElement?.querySelector("dd")?.textContent ?? "";
};

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("TransactionDetailsPage", () => {
  it("shows the register name and a Kasse wechseln link to the selection", async () => {
    open(SALE_ID, [sale()]);
    expect((await screen.findByTestId("register-name")).textContent).toContain("Kasse 1");
    expect(screen.getByRole("link", { name: "Kasse wechseln" }).getAttribute("href")).toBe(
      "/kassa",
    );
  });

  it("titles a sale with its number and links back to the overview", async () => {
    open(SALE_ID, [sale()]);
    expect(await screen.findByRole("heading", { level: 1, name: "Verkauf 2" })).toBeTruthy();
    const back = screen.getByRole("link", { name: "Zurück" });
    expect(back.getAttribute("href")).toBe(`/kassa/${REGISTER_ID}/tagesabschluss`);
  });

  it("shows the lines with the columns of the contract", async () => {
    open(SALE_ID, [sale()]);
    const table = await screen.findByRole("table", { name: "Positionen" });
    for (const header of [
      "Artikel",
      "Anzahl",
      "Einzelpreis",
      "Rabatt",
      "Anteil Verkaufsrabatt",
      "Betrag",
      "Steuersatz",
      "Konto",
    ]) {
      expect(within(table).getByRole("columnheader", { name: header })).toBeTruthy();
    }
    const candle = within(table).getByRole("row", { name: /Stumpenkerze rot/ });
    expect(candle.textContent).toContain("2");
    expect(candle.textContent).toContain(eur(9.9));
    expect(candle.textContent).toContain(`−${eur(1)}`);
    expect(candle.textContent).toContain(eur(18.8));
    expect(candle.textContent).toContain("4020");
    expect(candle.textContent).toContain("Kerzen");
    const book = within(table).getByRole("row", { name: /Kochbuch/ });
    expect(book.textContent).toContain("1,5");
  });

  it("shows subtotal, total, given and change", async () => {
    open(SALE_ID, [sale()]);
    await screen.findByRole("heading", { level: 1 });
    expect(figure("Zwischensumme")).toBe(eur(33.65));
    expect(figure("Summe")).toBe(eur(33.65));
    expect(figure("Gegeben")).toBe(eur(50));
    expect(figure("Rückgeld")).toBe(eur(16.35));
  });

  it("shows the tax table per rate", async () => {
    open(SALE_ID, [sale()]);
    const table = await screen.findByRole("table", { name: "Steuersätze" });
    const rate20 = within(table).getByRole("row", { name: /20/ });
    expect(rate20.textContent).toContain(eur(18.8));
    expect(rate20.textContent).toContain(eur(15.67));
    expect(rate20.textContent).toContain(eur(3.13));
  });

  it("shows the time, the person and the link to the stock movement", async () => {
    open(SALE_ID, [sale()]);
    await screen.findByRole("heading", { level: 1 });
    expect(figure("Zeit")).toContain("10:15");
    expect(figure("Person")).toBe("Erika Muster");
    const link = screen.getByRole("link", { name: "Zur Lagerbewegung" });
    expect(link.getAttribute("href")).toBe(`/start/lagerbewegungen/${MOVEMENT_ID}`);
  });

  it("tags a cancelled sale Storniert and links to its cancellation", async () => {
    open(SALE_ID, [sale({ cancelledBy: { id: CANCELLATION_ID, number: 4 } })]);
    await screen.findByRole("heading", { level: 1 });
    expect(screen.getByText("Storniert")).toBeTruthy();
    const link = screen.getByRole("link", { name: "Storno 4" });
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER_ID}/buchungen/${CANCELLATION_ID}`);
  });

  it("titles a cancellation Storno and links to the sale it cancels; it offers no cancel action", async () => {
    open(CANCELLATION_ID, [cancellation()]);
    expect(await screen.findByRole("heading", { level: 1, name: "Storno 4" })).toBeTruthy();
    const link = screen.getByRole("link", { name: "Storno zu Verkauf 2" });
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER_ID}/buchungen/${SALE_ID}`);
    expect(screen.queryByRole("button", { name: "Stornieren" })).toBeNull();
  });

  it("shows a deposit with its reason and without lines or tax table", async () => {
    open(DEPOSIT_ID, [deposit()]);
    expect(await screen.findByRole("heading", { level: 1, name: "Einlage 1" })).toBeTruthy();
    expect(figure("Grund")).toBe("Wechselgeld");
    expect(screen.queryByRole("table", { name: "Positionen" })).toBeNull();
    expect(screen.queryByRole("table", { name: "Steuersätze" })).toBeNull();
  });

  it("shows the state of a transaction that does not exist", async () => {
    open("0195f6a0-0000-7000-8000-00000000dead", []);
    expect(await screen.findByRole("alert")).toBeTruthy();
  });

  it("has no axe violations", async () => {
    open(SALE_ID, [sale()]);
    await screen.findByRole("heading", { level: 1 });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

// T127 (US7): cancellation of a sale from its details. Red until T131 adds the action and the confirmation.
// Contract: ui-routes.md "Transaction details" (action "Stornieren" on sales not cancelled, confirmation
// "Verkauf {Nr} stornieren?" / "{Betrag} werden ausgezahlt. Der Bestand wird zurückgebucht.").
const CANCEL_PATH = `/api/pos/registers/${REGISTER_ID}/transactions/${SALE_ID}/cancel`;

/** Serves the transaction for GET and answers the cancellation POST with `cancelAnswer`. */
function serveCancel(transactions: RegisterTransactionDetails[], cancelAnswer: () => Response) {
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const parsed = new URL(url, "http://localhost");
    if (init?.method === "POST" && parsed.pathname === CANCEL_PATH) {
      return Promise.resolve(cancelAnswer());
    }
    const id = parsed.pathname.split("/").pop() ?? "";
    const found = transactions.find((transaction) => transaction.id === id);
    return Promise.resolve(found ? json(200, found) : new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

const cancelPosts = (fetchMock: ReturnType<typeof serveCancel>) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      init?.method === "POST" && new URL(String(url), "http://localhost").pathname === CANCEL_PATH,
  );

function openWithCancel(cancelAnswer: () => Response = () => json(201, cancellation())) {
  const fetchMock = serveCancel([sale()], cancelAnswer);
  renderRoutes(routes, `/kassa/${REGISTER_ID}/buchungen/${SALE_ID}`, cashier);
  return fetchMock;
}

describe("TransactionDetailsPage: cancelling a sale", () => {
  it("offers Stornieren on a sale that is not cancelled", async () => {
    openWithCancel();
    expect(await screen.findByRole("button", { name: "Stornieren" })).toBeTruthy();
  });

  it("asks first with the sale number and the amount to pay out", async () => {
    const user = userEvent.setup();
    openWithCancel();
    await user.click(await screen.findByRole("button", { name: "Stornieren" }));
    const dialog = screen.getByRole("alertdialog", { name: "Verkauf 2 stornieren?" });
    expect(
      within(dialog).getByText(
        `${eur(28.2).replace(/\u00a0/g, " ")} werden ausgezahlt. Der Bestand wird zurückgebucht.`,
      ),
    ).toBeTruthy();
  });

  it("does nothing when the confirmation is cancelled", async () => {
    const user = userEvent.setup();
    const fetchMock = openWithCancel();
    await user.click(await screen.findByRole("button", { name: "Stornieren" }));
    const dialog = screen.getByRole("alertdialog", { name: "Verkauf 2 stornieren?" });
    await user.click(within(dialog).getByRole("button", { name: "Abbrechen" }));
    expect(cancelPosts(fetchMock)).toHaveLength(0);
  });

  it("sends one cancellation with a client id when confirmed", async () => {
    const user = userEvent.setup();
    const fetchMock = openWithCancel();
    await user.click(await screen.findByRole("button", { name: "Stornieren" }));
    const dialog = screen.getByRole("alertdialog", { name: "Verkauf 2 stornieren?" });
    await user.click(within(dialog).getByRole("button", { name: "Stornieren" }));
    await waitFor(() => expect(cancelPosts(fetchMock)).toHaveLength(1));
    const body = JSON.parse(String(cancelPosts(fetchMock)[0]?.[1]?.body)) as { id: string };
    expect(body.id).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i);
  });

  it("shows a refusal of a second cancellation in a dialog", async () => {
    const user = userEvent.setup();
    openWithCancel(() =>
      json(409, { code: "alreadyCancelled", cancellation: { id: CANCELLATION_ID, number: 4 } }),
    );
    await user.click(await screen.findByRole("button", { name: "Stornieren" }));
    const dialog = screen.getByRole("alertdialog", { name: "Verkauf 2 stornieren?" });
    await user.click(within(dialog).getByRole("button", { name: "Stornieren" }));
    const refusal = await screen.findByRole("alertdialog", { name: "Verkauf nicht möglich" });
    expect(within(refusal).getByRole("button", { name: "Schließen" })).toBeTruthy();
  });

  it("names the inactive location in the refusal of a cancellation", async () => {
    const user = userEvent.setup();
    openWithCancel(() => json(409, { code: "locationInactive", location: "Lager Nord" }));
    await user.click(await screen.findByRole("button", { name: "Stornieren" }));
    const dialog = screen.getByRole("alertdialog", { name: "Verkauf 2 stornieren?" });
    await user.click(within(dialog).getByRole("button", { name: "Stornieren" }));
    const refusal = await screen.findByRole("alertdialog", { name: "Verkauf nicht möglich" });
    expect(
      within(refusal).getByText(
        "Der Lagerort Lager Nord ist deaktiviert. Der Verkauf kann nicht storniert werden.",
      ),
    ).toBeTruthy();
  });

  it("offers no Stornieren on a sale that is already cancelled", async () => {
    const fetchMock = serveCancel([sale({ cancelledBy: { id: CANCELLATION_ID, number: 4 } })], () =>
      json(201, {}),
    );
    renderRoutes(routes, `/kassa/${REGISTER_ID}/buchungen/${SALE_ID}`, cashier);
    await screen.findByRole("heading", { level: 1, name: "Verkauf 2" });
    expect(screen.queryByRole("button", { name: "Stornieren" })).toBeNull();
    expect(cancelPosts(fetchMock)).toHaveLength(0);
  });
});
