// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Overview, closing, transaction details (extend 010)";
// tasks T061 (feature 013, US5). Card figures show next to the cash figures; the cash count compares cash only; the day's
// card payments are listed in the closing; the transaction list shows the payment method ("Zahlart").
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { goToCount } from "./closingTestUtils";
import { DayClosingPage } from "../../../src/sections/pos/DayClosingPage";
import { DayClosingsPage } from "../../../src/sections/pos/DayClosingsPage";
import type {
  DayFigures,
  RegisterOverview,
  RegisterTransaction,
} from "../../../src/sections/pos/types";
import { REGISTER_ID, cashier, eur, json, renderRoutes, setLayout } from "./posTestUtils";
import { closingOf, overviewOf, serveClosing } from "./closingTestUtils";

const at = (hour: number, minute: number) => new Date(2026, 10, 14, hour, minute).toISOString();

/** A day with 10,00 € and 5,00 € cash and 25,00 € and 15,00 € by card: cash 15,00, card 40,00 in two payments. */
const cardFigures: DayFigures = {
  openingBalance: 100,
  salesCount: 3,
  grossTurnover: 55,
  salesGross: 55,
  cancellationsGross: 0,
  clearingTotal: null,
  returnsTotal: 0,
  cancellationsCount: 0,
  cancellationsTotal: 0,
  discountsTotal: 0,
  taxTotals: [{ taxRate: 20, gross: 55, net: 45.83, tax: 9.17 }],
  deposits: 0,
  withdrawals: 0,
  expectedBalance: 115,
  lastNumber: 5,
  cashTurnover: 15,
  cardTurnover: 40,
  cardCount: 2,
  paymentMethods: [
    { method: "cash", count: 1, total: 15 },
    { method: "card", count: 2, total: 40 },
  ],
  cardPayments: [
    {
      recordedAt: at(10, 15),
      number: 2,
      kind: "sale",
      amount: 25,
      terminalName: "Solo Theke",
      transactionCode: "TX-0001",
    },
    {
      recordedAt: at(14, 40),
      number: 4,
      kind: "sale",
      amount: 15,
      terminalName: "Solo Theke",
      transactionCode: "TX-0002",
    },
  ],
};

const transaction = (patch: Partial<RegisterTransaction>): RegisterTransaction => ({
  id: "0195f6a0-0000-7000-8000-000000000a01",
  number: 1,
  kind: "sale",
  recordedAt: at(9, 0),
  recordedBy: "Erika Muster",
  amount: 5,
  balanceAfter: 105,
  reason: null,
  lineCount: 1,
  cancelledBy: null,
  cancels: null,
  paymentMethod: "cash",
  print: { status: "notPrinted", copies: 0 },
  ...patch,
});

/** An overview of the card day, with one sale per payment method. */
function cardOverview(): RegisterOverview {
  const base = overviewOf({ balance: 115, lastNumber: 5 });
  return {
    ...base,
    day: { ...base.day!, figures: cardFigures },
    transactions: [
      transaction({
        id: "0195f6a0-0000-7000-8000-000000000a03",
        number: 4,
        amount: 47.3,
        paymentMethod: "cashAndCard",
      }),
      transaction({
        id: "0195f6a0-0000-7000-8000-000000000a02",
        number: 2,
        amount: 25,
        paymentMethod: "card",
      }),
      transaction({
        id: "0195f6a0-0000-7000-8000-000000000a01",
        number: 1,
        amount: 5,
        paymentMethod: "cash",
      }),
    ],
    totalCount: 3,
  };
}

const overviewRoutes = [
  {
    path: "/kassa/:id/tagesabschluss",
    element: (
      <main>
        <DayClosingPage />
      </main>
    ),
  },
  { path: "/kassa/:id/buchungen/:transactionId", element: <main>Buchung</main> },
  { path: "/kassa/:id", element: <main>Verkauf</main> },
];

function openOverview(overview: RegisterOverview) {
  vi.stubGlobal(
    "fetch",
    vi.fn((url: string) => {
      const parsed = new URL(url, "http://localhost");
      if (parsed.pathname === `/api/pos/registers/${REGISTER_ID}/overview`) {
        const group = parsed.searchParams.get("group");
        const kinds =
          group === "cashMovements" ? ["deposit", "withdrawal"] : ["sale", "cancellation"];
        const transactions = overview.transactions.filter((item) => kinds.includes(item.kind));
        return Promise.resolve(
          json(200, { ...overview, transactions, totalCount: transactions.length }),
        );
      }
      return Promise.resolve(new Response(null, { status: 404 }));
    }),
  );
  renderRoutes(overviewRoutes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);
}

const closingRoutes = [
  {
    path: "/kassa/:id/tagesabschluss",
    element: (
      <main>
        <DayClosingPage />
      </main>
    ),
  },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
  { path: "/kassa/:id", element: <main>Verkauf</main> },
];

function openClosing(overview: RegisterOverview) {
  serveClosing({ overviews: [overview] });
  renderRoutes(closingRoutes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);
}

const listRoutes = [
  {
    path: "/kassa/:id/tagesabschluesse",
    element: (
      <main>
        <DayClosingsPage />
      </main>
    ),
  },
  { path: "/kassa/:id/uebersicht", element: <main>Übersicht</main> },
  { path: "/kassa/:id/tagesabschluss", element: <main>Tagesabschluss</main> },
];

beforeEach(() => {
  setLayout(false);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("overview card figures", () => {
  it("shows the sales count, davon bar, davon Karte, Rücknahmen and Rabatte no longer below the calculation", async () => {
    openOverview(cardOverview());
    await screen.findByRole("heading", { level: 1, name: /^Tagesabschluss / });
    expect(screen.queryByText("Verkäufe (Anzahl)", { selector: "dt" })).toBeNull();
    expect(screen.queryByText("davon bar", { selector: "dt" })).toBeNull();
    expect(screen.queryByText(/davon Karte/, { selector: "dt" })).toBeNull();
    expect(screen.queryByText("Rabatte", { selector: "dt" })).toBeNull();
  });

  it("subtracts the card payments in the calculation and ends on the Soll-Kassastand", async () => {
    openOverview(cardOverview());
    await screen.findByRole("heading", { level: 1, name: /^Tagesabschluss / });
    const table = screen.getByRole("table", { name: "Berechnung des Soll-Kassastands" });
    const rows = within(table)
      .getAllByRole("row")
      .map((row) => row.textContent);
    expect(rows).toEqual([
      `Umsatz brutto (3)${eur(55)}`,
      `−Stornos (0)${eur(0)}`,
      `−Kartenzahlungen (2)${eur(40)}`,
      `=Barumsatz${eur(15)}`,
      `+Anfangsbestand${eur(100)}`,
      `+Einlagen (0)${eur(0)}`,
      `−Entnahmen (0)${eur(0)}`,
      `=Soll-Kassastand${eur(115)}`,
    ]);
  });

  it("keeps the cash-only figures for a day without card payments", async () => {
    openOverview(overviewOf({ balance: 165.6 }));
    await screen.findByRole("heading", { level: 1, name: /^Tagesabschluss / });
    expect(screen.queryByText("davon bar", { selector: "dt" })).toBeNull();
    expect(screen.queryByText(/davon Karte/, { selector: "dt" })).toBeNull();
    const table = screen.getByRole("table", { name: "Berechnung des Soll-Kassastands" });
    expect(within(table).queryByText(/^Kartenzahlungen/)).toBeNull();
    expect(within(table).getByText("Soll-Kassastand")).toBeTruthy();
  });

  it("lists the payment method of every transaction in the column Zahlart", async () => {
    openOverview(cardOverview());
    await userEvent.setup().click(await screen.findByRole("button", { name: /^Belege/ }));
    const table = (await screen.findByRole("table", { name: "Belege" })) as HTMLElement;
    expect(within(table).getByRole("columnheader", { name: "Zahlart" })).toBeTruthy();
    const cells = [...table.querySelectorAll("tbody tr")].map(
      (row) => within(row as HTMLElement).getAllByRole("cell")[7]?.textContent,
    );
    expect(cells).toEqual(["Bar + Karte", "Karte", "Bar"]);
  });

  it("has no axe violations with card figures", async () => {
    openOverview(cardOverview());
    await screen.findByRole("heading", { level: 1, name: /^Tagesabschluss / });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("closing card payments", () => {
  it("lists the day's card payments with the columns and the total Summe Karte", async () => {
    openClosing(cardOverview());
    expect(
      (await screen.findByRole("button", { name: /^Kartenzahlungen/ })).getAttribute(
        "aria-expanded",
      ),
    ).toBe("false");
    await userEvent.setup().click(screen.getByRole("button", { name: /^Kartenzahlungen/ }));
    const section = await screen.findByRole("region", { name: /^Kartenzahlungen/ });
    expect(within(section).getByRole("table")).toBeTruthy();
    for (const column of ["Zeit", "Nr.", "Art", "Betrag", "Terminal", "Beleg-Nr. SumUp"]) {
      expect(within(section).getByRole("columnheader", { name: column })).toBeTruthy();
    }
    const rows = within(section).getAllByRole("row").slice(1);
    expect(rows.map((row) => row.textContent)).toEqual([
      expect.stringContaining("TX-0001"),
      expect.stringContaining("TX-0002"),
      expect.stringContaining("Summe Karte"),
    ]);
    expect(within(section).getByText("Summe Karte").closest("tr")?.textContent).toContain(eur(40));
  });

  it("states that card payments are not part of the cash register", async () => {
    openClosing(cardOverview());
    expect(
      await screen.findByText("Kartenzahlungen sind nicht in der Kassa und werden nicht gezählt."),
    ).toBeTruthy();
  });

  it("shows the empty text on a day without card payments", async () => {
    openClosing(overviewOf());
    expect(await screen.findByText("Keine Kartenzahlungen an diesem Tag.")).toBeTruthy();
  });

  it("the target label names the cash count on a day with card payments", async () => {
    openClosing(cardOverview());
    await screen.findByRole("button", { name: /^Kartenzahlungen/ });
    await goToCount(userEvent.setup());
    expect(document.body.textContent).toContain(`Soll-Bestand (bar) ${eur(115)}`);
  });

  it("refuses the closing while a card payment runs on the register", async () => {
    const user = userEvent.setup();
    serveClosing({
      overviews: [cardOverview()],
      close: () => json(409, { code: "cardPaymentRunning" }),
    });
    renderRoutes(closingRoutes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);
    await screen.findByRole("button", { name: /^Kartenzahlungen/ });
    await goToCount(userEvent.setup());
    await user.click(screen.getByRole("radio", { name: "Gesamtbetrag" }));
    const total = screen.getByRole("textbox", { name: "Gezählter Betrag" });
    await user.clear(total);
    await user.type(total, "115");
    await user.click(screen.getByRole("button", { name: "Tag abschließen" }));
    const dialog = await screen.findByRole("alertdialog", { name: "Tag nicht abgeschlossen" });
    expect(dialog.textContent).toContain("Auf dieser Kassa läuft gerade eine Kartenzahlung.");
  });

  it("has no axe violations with the card section", async () => {
    openClosing(cardOverview());
    await screen.findByRole("button", { name: /^Kartenzahlungen/ });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("closed days with card payments", () => {
  it("shows the card turnover of a closed day under its turnover", async () => {
    serveClosing({
      overviews: [overviewOf()],
      closings: [closingOf({ figures: cardFigures, expected: 115, counted: 115 })],
    });
    renderRoutes(listRoutes, `/kassa/${REGISTER_ID}/tagesabschluesse`, cashier);
    expect(await screen.findByText(/^davon Karte .*\(2 Zahlungen\)$/)).toBeTruthy();
  });
});
