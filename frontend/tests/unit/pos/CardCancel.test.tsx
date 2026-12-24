// Red until T072 (frontend/src/sections/pos/TransactionDetailsPage.tsx and i18n/de.ts) carry the card cancellation texts.
// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Overview, closing, transaction details" (Storno
// confirmation for a card sale, refund failure, cancellation details "Karte −{Betrag} (Erstattung)"); quickstart scenario 11.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { TransactionDetailsPage } from "../../../src/sections/pos/TransactionDetailsPage";
import type { RegisterTransactionDetails } from "../../../src/sections/pos/types";
import { REGISTER_ID, cashier, eur, json, renderRoutes } from "./posTestUtils";

const SALE_ID = "0195f6a0-0000-7000-8000-0000000000e2";
const CANCELLATION_ID = "0195f6a0-0000-7000-8000-0000000000e4";
const CANCEL_PATH = `/api/pos/registers/${REGISTER_ID}/transactions/${SALE_ID}/cancel`;

/** `eur` with plain spaces: the text matcher of testing-library compares normalised text. */
const plain = (value: number) => eur(value).replace(/\u00a0/g, " ");

/** A card sale of 25,00 € (no cash part). */
const cardSale = (): RegisterTransactionDetails => ({
  id: SALE_ID,
  number: 2,
  kind: "sale",
  recordedAt: new Date(2026, 10, 14, 10, 15).toISOString(),
  recordedBy: "Erika Muster",
  amount: 0,
  balanceAfter: 100,
  reason: null,
  lineCount: 1,
  cancelledBy: null,
  cancels: null,
  register: { id: REGISTER_ID, name: "Kasse 1" },
  businessDay: "2026-11-14",
  lines: [],
  subtotal: 25,
  discount: null,
  total: 25,
  taxTotals: [],
  paymentMethod: "card",
  cardAmount: 25,
  card: { amount: 25, terminalName: "Solo Theke", transactionCode: "TX-0001" },
  given: null,
  change: null,
  stockMovementId: null,
  prints: { status: "printed", copies: 0 },
  print: { status: "printed", copies: 0 },
});

/** A split sale: 5,00 € cash and 15,00 € by card. */
const splitSale = (): RegisterTransactionDetails => ({
  ...cardSale(),
  amount: 5,
  total: 20,
  subtotal: 20,
  paymentMethod: "cashAndCard",
  cardAmount: 15,
  card: { amount: 15, terminalName: "Solo Theke", transactionCode: "TX-0002" },
});

/** The cancellation of the card sale: the card part is refunded, the amount and the cash stay at zero. */
const cardCancellation = (): RegisterTransactionDetails => ({
  id: CANCELLATION_ID,
  number: 4,
  kind: "cancellation",
  recordedAt: new Date(2026, 10, 14, 10, 30).toISOString(),
  recordedBy: "Erika Muster",
  amount: 0,
  balanceAfter: 100,
  reason: null,
  lineCount: 1,
  cancelledBy: null,
  cancels: { id: SALE_ID, number: 2 },
  register: { id: REGISTER_ID, name: "Kasse 1" },
  businessDay: "2026-11-14",
  lines: [],
  subtotal: 25,
  discount: null,
  total: -25,
  taxTotals: [],
  paymentMethod: "card",
  cardAmount: -25,
  card: null,
  given: null,
  change: null,
  stockMovementId: null,
  prints: { status: "printed", copies: 0 },
  print: { status: "printed", copies: 0 },
});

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

/** Serves the transactions for GET and answers the cancellation POST with `cancelAnswer`. */
function serve(transactions: RegisterTransactionDetails[], cancelAnswer?: () => Response) {
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    const parsed = new URL(url, "http://localhost");
    if (init?.method === "POST" && parsed.pathname === CANCEL_PATH && cancelAnswer) {
      return Promise.resolve(cancelAnswer());
    }
    const id = parsed.pathname.split("/").pop() ?? "";
    const found = transactions.find((transaction) => transaction.id === id);
    return Promise.resolve(found ? json(200, found) : new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

const cancelPosts = (fetchMock: ReturnType<typeof serve>) =>
  fetchMock.mock.calls.filter(
    ([url, init]) =>
      init?.method === "POST" && new URL(String(url), "http://localhost").pathname === CANCEL_PATH,
  );

const figure = (label: string) => {
  const term = screen.getByText(label, { selector: "dt" });
  return term.parentElement?.querySelector("dd")?.textContent ?? "";
};

/** Opens the card sale (or split sale), presses Stornieren and confirms; returns the open confirmation dialog. */
async function confirmCancel(sale: RegisterTransactionDetails, cancelAnswer?: () => Response) {
  const user = userEvent.setup();
  const fetchMock = serve([sale], cancelAnswer);
  renderRoutes(routes, `/kassa/${REGISTER_ID}/buchungen/${SALE_ID}`, cashier);
  await user.click(await screen.findByRole("button", { name: "Stornieren" }));
  const dialog = screen.getByRole("alertdialog", { name: "Verkauf 2 stornieren?" });
  return { user, fetchMock, dialog };
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Storno of a card sale: confirmation", () => {
  it("says the card part is refunded to the card", async () => {
    const { dialog } = await confirmCancel(cardSale());
    expect(
      within(dialog).getByText(`${plain(25)} werden auf die Karte zurückerstattet.`),
    ).toBeTruthy();
  });

  it("does not promise a cash payout for a card sale", async () => {
    const { dialog } = await confirmCancel(cardSale());
    expect(within(dialog).queryByText(/werden bar ausbezahlt/)).toBeNull();
  });

  it("names the card refund and the cash payout of a split sale", async () => {
    const { dialog } = await confirmCancel(splitSale());
    expect(
      within(dialog).getByText(
        `${plain(15)} werden auf die Karte zurückerstattet. ${plain(5)} werden bar ausbezahlt.`,
      ),
    ).toBeTruthy();
  });
});

describe("Storno of a card sale: refund failure", () => {
  it("shows the failure text when SumUp refuses the refund", async () => {
    const { user, fetchMock, dialog } = await confirmCancel(cardSale(), () =>
      json(409, { code: "cardRefundFailed", detail: { code: "serviceUnavailable" } }),
    );
    await user.click(within(dialog).getByRole("button", { name: "Stornieren" }));
    const refusal = await screen.findByRole("alertdialog", { name: "Verkauf nicht möglich" });
    expect(
      within(refusal).getByText(
        "Die Erstattung auf die Karte ist fehlgeschlagen. Bitte später erneut stornieren.",
      ),
    ).toBeTruthy();
    expect(cancelPosts(fetchMock)).toHaveLength(1);
  });

  it("adds that the refunds are not enabled on the SumUp account for refundNotAllowed", async () => {
    const { user, dialog } = await confirmCancel(cardSale(), () =>
      json(409, { code: "cardRefundFailed", detail: { code: "refundNotAllowed" } }),
    );
    await user.click(within(dialog).getByRole("button", { name: "Stornieren" }));
    const refusal = await screen.findByRole("alertdialog", { name: "Verkauf nicht möglich" });
    expect(
      within(refusal).getByText(
        "Die Erstattung auf die Karte ist fehlgeschlagen. Bitte später erneut stornieren. Im SumUp-Konto sind Erstattungen nicht freigeschaltet.",
      ),
    ).toBeTruthy();
  });
});

describe("Transaction details: card part of a cancellation", () => {
  it("shows the card refund as a deduction with the refund note", async () => {
    serve([cardCancellation()]);
    renderRoutes(routes, `/kassa/${REGISTER_ID}/buchungen/${CANCELLATION_ID}`, cashier);
    await screen.findByRole("heading", { level: 1, name: "Storno 4" });
    expect(figure("Karte")).toBe(`−${eur(25)} (Erstattung)`);
  });

  it("has no axe violations for a card cancellation", async () => {
    serve([cardCancellation()]);
    renderRoutes(routes, `/kassa/${REGISTER_ID}/buchungen/${CANCELLATION_ID}`, cashier);
    await screen.findByRole("heading", { level: 1, name: "Storno 4" });
    await waitFor(() => expect(figure("Karte")).not.toBe(""));
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
