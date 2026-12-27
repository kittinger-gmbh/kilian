// Contract: specs/017-kommissionsware/contracts/ui-routes.md "Tagesabschluss, transaction details, day report"; tasks T070
// (feature 017, US5). A line on a Verrechnungskonto has no tax rate ("ohne USt", never "0 %"); its amount has its own row
// "Verrechnung (ohne USt)" in the tax table, without net and tax, so the gross amounts add up to the total.
import { screen, within } from "@testing-library/react";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { TransactionDetailsPage } from "../../../src/sections/pos/TransactionDetailsPage";
import type { RegisterTransactionDetails, SaleLine } from "../../../src/sections/pos/types";
import { REGISTER_ID, cashier, eur, json, renderRoutes } from "./posTestUtils";

const SALE_ID = "0195f6a0-0000-7000-8000-0000000000e2";
const LABEL = "Verrechnung (ohne USt)";

const line = (patch: Partial<SaleLine>): SaleLine => ({
  position: 1,
  articleId: "a1",
  articleName: "Kerze",
  ean: null,
  count: 1,
  unitPrice: 12,
  lineDiscount: 0,
  distributedDiscount: 0,
  lineTotal: 12,
  taxRate: 20,
  account: {
    id: "acc-4020",
    accountNumber: 4020,
    name: "Kerzen",
    kind: "proceeds",
    isActive: true,
  },
  lineDiscountSource: "none",
  customerDiscountEligible: true,
  ...patch,
});

const card = line({
  position: 2,
  articleId: "a2",
  articleName: "Glückwunschkarte",
  unitPrice: 5,
  lineTotal: 5,
  taxRate: null,
  account: {
    id: "acc-3600",
    accountNumber: 3600,
    name: "Verrechnung Karten",
    kind: "clearing",
    isActive: true,
  },
});

function sale(patch: Partial<RegisterTransactionDetails>): RegisterTransactionDetails {
  return {
    id: SALE_ID,
    number: 2,
    kind: "sale",
    recordedAt: new Date(2026, 10, 14, 10, 15).toISOString(),
    recordedBy: "Erika Muster",
    amount: 17,
    balanceAfter: 117,
    reason: null,
    lineCount: 2,
    cancelledBy: null,
    cancels: null,
    register: { id: REGISTER_ID, name: "Kasse 1" },
    businessDay: "2026-11-14",
    lines: [line({}), card],
    subtotal: 17,
    discount: null,
    total: 17,
    taxTotals: [{ taxRate: 20, gross: 12, net: 10, tax: 2 }],
    clearingTotal: 5,
    paymentMethod: "cash",
    given: null,
    change: null,
    turnoverAfter: 17,
    stockMovementId: null,
    prints: { status: "printed", copies: 0 },
    print: { status: "printed", copies: 0 },
    ...patch,
  };
}

async function open(transaction: RegisterTransactionDetails) {
  vi.stubGlobal(
    "fetch",
    vi.fn((url: string) => {
      const path = new URL(url, "http://localhost").pathname;
      return Promise.resolve(
        path.endsWith(`/transactions/${SALE_ID}`)
          ? json(200, transaction)
          : new Response(null, { status: 404 }),
      );
    }),
  );
  renderRoutes(
    [
      {
        path: "/kassa/:id/buchungen/:transactionId",
        element: (
          <main>
            <TransactionDetailsPage />
          </main>
        ),
      },
    ],
    `/kassa/${REGISTER_ID}/buchungen/${SALE_ID}`,
    cashier,
  );
  await screen.findByRole("heading", { level: 1 });
}

const cells = (table: HTMLElement) =>
  within(table)
    .getAllByRole("row")
    .slice(1)
    .map((row) =>
      within(row)
        .getAllByRole("cell")
        .map((cell) => cell.textContent ?? ""),
    );

const taxTable = () => screen.getByRole("table", { name: "Steuersätze" });
const rateColumn = () =>
  cells(screen.getByRole("table", { name: "Positionen" })).map((row) => row[6]);

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("transaction details with a Verrechnungskonto", () => {
  it("says ohne USt for the line without a rate and adds the row to the tax table", async () => {
    await open(sale({}));
    expect(rateColumn()).toEqual(["20 %", "ohne USt"]);
    expect(cells(taxTable())).toEqual([
      ["20 %", eur(12), eur(10), eur(2)],
      [LABEL, eur(5), "–", "–"],
    ]);
    expect(document.body.textContent).not.toMatch(/(^|[^0-9,])0 %/);
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("shows the tax table for a sale that has Verrechnung lines only", async () => {
    await open(
      sale({ lines: [card], subtotal: 5, total: 5, amount: 5, taxTotals: [], clearingTotal: 5 }),
    );
    expect(cells(taxTable())).toEqual([[LABEL, eur(5), "–", "–"]]);
  });

  it("shows the negative amount of a cancellation", async () => {
    await open(
      sale({
        kind: "cancellation",
        amount: -17,
        total: -17,
        taxTotals: [{ taxRate: 20, gross: -12, net: -10, tax: -2 }],
        clearingTotal: -5,
      }),
    );
    expect(cells(taxTable())[1]).toEqual([LABEL, eur(-5), "–", "–"]);
  });

  it("shows nothing new on a sale without such lines", async () => {
    await open(sale({ lines: [line({})], total: 12, amount: 12, clearingTotal: null }));
    expect(rateColumn()).toEqual(["20 %"]);
    expect(cells(taxTable())).toEqual([["20 %", eur(12), eur(10), eur(2)]]);
    expect(document.body.textContent).not.toContain("Verrechnung");
    expect(document.body.textContent).not.toContain("ohne USt");
  });
});
