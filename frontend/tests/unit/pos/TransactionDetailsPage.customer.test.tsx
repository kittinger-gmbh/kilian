// Red until T081 (frontend/src/sections/pos/TransactionDetailsPage.tsx) shows the customer: the sale's `customer` and the
// line fields are not rendered yet. Contract: specs/015-customer-management/contracts/ui-routes.md "Kassa" (receipt
// details), openapi `getRegisterTransaction` (`customer: CustomerLink | SaleCustomer`, line fields), FR-032.
// The link to the customer needs `customers.view`; the link data of the transaction is shown to every caller.
import { screen, within } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { TransactionDetailsPage } from "../../../src/sections/pos/TransactionDetailsPage";
import type { RegisterTransactionDetails } from "../../../src/sections/pos/types";
import { ERIKA, problem } from "./customerTestUtils";
import { REGISTER_ID, cashier, json, renderRoutes } from "./posTestUtils";

const SALE_ID = "0195f6a0-0000-7000-8000-0000000000e2";
const account = {
  id: "acc-4020",
  accountNumber: 4020,
  name: "Kerzen",
  kind: "proceeds" as const,
  isActive: true,
};

/** The sale fields of the customer feature on top of 010's details (contract `SaleCustomer`, `SaleLine`). */
type WithCustomer = RegisterTransactionDetails & {
  customer: {
    id: string;
    displayName: string;
    status: "active";
    discountPercent: number;
    discountLevelName: string | null;
    customerDiscount: number;
  } | null;
};

/** A sale with a customer: the first line got the customer default (10 %), the second an entered 15 %. */
function customerSale(patch: Partial<WithCustomer> = {}): WithCustomer {
  return {
    id: SALE_ID,
    number: 2,
    kind: "sale",
    recordedAt: new Date(2026, 10, 14, 10, 15).toISOString(),
    recordedBy: "Erika Muster",
    amount: 105.9,
    balanceAfter: 205.9,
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
        count: 10,
        unitPrice: 9.9,
        lineDiscount: 9.9,
        distributedDiscount: 0,
        lineDiscountSource: "customer",
        lineDiscountPercent: 10,
        customerDiscountEligible: true,
        lineTotal: 89.1,
        taxRate: 20,
        account,
      },
      {
        position: 2,
        articleId: "a2",
        articleName: "Kochbuch",
        ean: null,
        count: 1,
        unitPrice: 20,
        lineDiscount: 3,
        distributedDiscount: 0,
        lineDiscountSource: "entered",
        lineDiscountPercent: 15,
        customerDiscountEligible: true,
        lineTotal: 17,
        taxRate: 10,
        account,
      },
    ],
    subtotal: 106.1,
    discount: null,
    total: 106.1,
    taxTotals: [],
    paymentMethod: "cash",
    given: 110,
    change: 3.9,
    turnoverAfter: 1.5,
    stockMovementId: null,
    customer: {
      id: ERIKA.id,
      displayName: ERIKA.displayName,
      status: "active",
      discountPercent: 10,
      discountLevelName: "Stammkunde",
      customerDiscount: 9.9,
    },
    ...patch,
  } as WithCustomer;
}

function serveTransactions(transactions: RegisterTransactionDetails[]) {
  const fetchMock = vi.fn((url: string) => {
    const parsed = new URL(url, "http://localhost");
    const id = parsed.pathname.split("/").pop() ?? "";
    const found = transactions.find((transaction) => transaction.id === id);
    if (parsed.pathname.includes("/transactions/") && found) {
      return Promise.resolve(json(200, found));
    }
    return Promise.resolve(problem(404, "notFound"));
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

const withCustomersView = {
  ...cashier,
  permissions: [...cashier.permissions, "customers.view"],
} as typeof cashier;

function open(transaction: RegisterTransactionDetails, user = cashier) {
  serveTransactions([transaction]);
  renderRoutes(routes, `/kassa/${REGISTER_ID}/buchungen/${SALE_ID}`, user);
}

const rowOf = (article: string) =>
  within(screen.getByRole("table", { name: "Positionen" })).getByRole("row", {
    name: new RegExp(article),
  });

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("TransactionDetailsPage: the customer of a sale", () => {
  it("links Kunde with the name to the customer with customers.view", async () => {
    open(customerSale(), withCustomersView);
    const link = await screen.findByRole("link", { name: "Kunde: Erika Muster" });
    expect(link.getAttribute("href")).toBe(`/kunden/${ERIKA.id}`);
  });

  it("shows Kunde with the name as plain text without customers.view", async () => {
    open(customerSale());
    expect(await screen.findByText("Kunde: Erika Muster")).toBeTruthy();
    expect(screen.queryByRole("link", { name: "Kunde: Erika Muster" })).toBeNull();
  });

  it("shows the level and its percentage", async () => {
    open(customerSale(), withCustomersView);
    expect(await screen.findByText("Stammkunde · 10 %")).toBeTruthy();
  });

  it("marks a line with the customer default as Kundenrabatt with its percentage", async () => {
    open(customerSale(), withCustomersView);
    await screen.findByRole("table", { name: "Positionen" });
    const row = rowOf("Stumpenkerze rot");
    expect(row.textContent).toContain("Kundenrabatt");
    expect(row.textContent).toContain("10 %");
  });

  it("marks a line with an entered percentage as Rabatt with its percentage, not as Kundenrabatt", async () => {
    open(customerSale(), withCustomersView);
    await screen.findByRole("table", { name: "Positionen" });
    const row = rowOf("Kochbuch");
    expect(row.textContent).toContain("Rabatt 15 %");
    expect(row.textContent).not.toContain("Kundenrabatt");
  });

  it("shows no customer lines for a sale without a customer", async () => {
    open(
      customerSale({
        customer: null,
        lines: (customerSale().lines ?? []).map((line) => ({
          ...line,
          lineDiscountSource: "entered",
          lineDiscountPercent: null,
        })),
      }),
      withCustomersView,
    );
    await screen.findByRole("heading", { level: 1, name: "Verkauf 2" });
    expect(screen.queryByText(/Kunde:/)).toBeNull();
    expect(screen.queryByText(/Kundenrabatt/)).toBeNull();
  });
});
