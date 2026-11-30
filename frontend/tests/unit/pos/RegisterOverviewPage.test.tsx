// Red until T086 (frontend/src/sections/pos/RegisterOverviewPage.tsx) exists.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Overview", openapi `getRegisterOverview`.
// Balance most prominent; figures as a definition list; tax table; transaction table with "Storniert" tag, rows link to the
// details, paging by 50 (`page`), `?datum=` selects another day (`date`).
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { RegisterOverviewPage } from "../../../src/sections/pos/RegisterOverviewPage";
import type { RegisterOverview, RegisterTransaction } from "../../../src/sections/pos/types";
import { REGISTER_1, REGISTER_ID, cashier, eur, json, renderRoutes } from "./posTestUtils";

const SALE_ID = "0195f6a0-0000-7000-8000-0000000000e2";
const CANCELLATION_ID = "0195f6a0-0000-7000-8000-0000000000e4";
const DEPOSIT_ID = "0195f6a0-0000-7000-8000-0000000000e1";

const sale: RegisterTransaction = {
  id: SALE_ID,
  number: 2,
  kind: "sale",
  recordedAt: new Date(2026, 10, 14, 10, 15).toISOString(),
  recordedBy: "Erika Muster",
  amount: 28.2,
  balanceAfter: 128.2,
  reason: null,
  lineCount: 2,
  cancelledBy: { id: CANCELLATION_ID, number: 4 },
  cancels: null,
};

const cancellation: RegisterTransaction = {
  id: CANCELLATION_ID,
  number: 4,
  kind: "cancellation",
  recordedAt: new Date(2026, 10, 14, 10, 30).toISOString(),
  recordedBy: "Erika Muster",
  amount: -28.2,
  balanceAfter: 100,
  reason: null,
  lineCount: 2,
  cancelledBy: null,
  cancels: { id: SALE_ID, number: 2 },
};

const deposit: RegisterTransaction = {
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
};

/** Overview of "Kasse 1" with a closed-out balance of 165,60 €; the figures are the day's (see the DayFigures contract). */
function overviewOf(patch: Partial<RegisterOverview> = {}): RegisterOverview {
  return {
    register: REGISTER_1,
    balance: 165.6,
    dayStatus: "open",
    day: {
      date: "2026-11-14",
      status: "open",
      figures: {
        openingBalance: 100,
        salesCount: 1,
        grossTurnover: 28.2,
        returnsTotal: 0,
        cancellationsCount: 1,
        cancellationsTotal: -28.2,
        discountsTotal: 1,
        taxTotals: [
          { taxRate: 20, gross: 18.3, net: 15.25, tax: 3.05 },
          { taxRate: 10, gross: 9.9, net: 9, tax: 0.9 },
        ],
        deposits: 100,
        withdrawals: -20,
        expectedBalance: 165.6,
        lastNumber: 4,
        // Card figures (feature 013): no card payment on this day.
        cashTurnover: 28.2,
        cardTurnover: 0,
        cardCount: 0,
        paymentMethods: [],
        cardPayments: [],
      },
      closingId: null,
      canReopen: false,
    },
    transactions: [deposit, cancellation, sale],
    page: 1,
    totalCount: 3,
    ...patch,
  };
}

/** Serves `GET …/overview` (recording the query) and answers 404 for other registers. */
function serveOverview(overview: RegisterOverview = overviewOf()) {
  const fetchMock = vi.fn((url: string) => {
    const parsed = new URL(url, "http://localhost");
    if (parsed.pathname === `/api/pos/registers/${REGISTER_ID}/overview`) {
      return Promise.resolve(json(200, overview));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

function overviewQueries(fetchMock: ReturnType<typeof serveOverview>) {
  return fetchMock.mock.calls
    .map(([url]) => new URL(String(url), "http://localhost").searchParams)
    .map((params) => Object.fromEntries(params.entries()));
}

const routes = [
  {
    path: "/kassa/:id/uebersicht",
    element: (
      <main>
        <RegisterOverviewPage />
      </main>
    ),
  },
  { path: "/kassa/:id/buchungen/:transactionId", element: <main>Buchung</main> },
  { path: "/kassa/:id", element: <main>Verkauf</main> },
];

function open(path = `/kassa/${REGISTER_ID}/uebersicht`, overview?: RegisterOverview) {
  return openRouter(path, overview).fetchMock;
}

function openRouter(path = `/kassa/${REGISTER_ID}/uebersicht`, overview?: RegisterOverview) {
  const fetchMock = serveOverview(overview);
  const router = renderRoutes(routes, path, cashier);
  return { fetchMock, router };
}

/** The value of one figure: the `dd` of the `dt` with the label. */
const figure = (label: string | RegExp) => {
  const term = screen.getByText(label, { selector: "dt" });
  return term.parentElement?.querySelector("dd")?.textContent ?? "";
};

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("RegisterOverviewPage", () => {
  it("shows the balance most prominently under the register heading", async () => {
    open();
    expect(
      await screen.findByRole("heading", { level: 1, name: "Übersicht Kasse 1" }),
    ).toBeTruthy();
    // The money text holds a no-break space; the text matcher normalizes whitespace, so compare the text content.
    const balance = screen.getByText(/^Kassastand/);
    expect(balance.textContent).toBe(`Kassastand ${eur(165.6)}`);
    expect(balance).toBeTruthy();
    expect(balance.tagName).not.toBe("H1");
  });

  it("lists the figures of the day as a definition list, the target balance equal to the balance", async () => {
    open();
    await screen.findByRole("heading", { level: 1 });
    expect(figure("Anfangsbestand")).toBe(eur(100));
    expect(figure("Verkäufe (Anzahl)")).toBe("1");
    expect(figure("Umsatz brutto")).toBe(eur(28.2));
    expect(figure("Rücknahmen")).toBe(eur(0));
    expect(figure(/^Stornos/)).toBe(eur(-28.2));
    expect(figure("Rabatte")).toBe(eur(1));
    expect(figure("Einlagen")).toBe(eur(100));
    expect(figure("Entnahmen")).toBe(eur(-20));
    expect(figure("Soll-Bestand")).toBe(eur(165.6));
  });

  it("shows the tax table per rate with gross, net and tax", async () => {
    open();
    const table = await screen.findByRole("table", { name: "Umsatz nach Steuersatz" });
    const rows = within(table).getAllByRole("row");
    expect(rows[0]?.textContent).toContain("Satz");
    expect(rows[0]?.textContent).toContain("Netto");
    const rate20 = within(table).getByRole("row", { name: /20/ });
    expect(rate20.textContent).toContain(eur(18.3));
    expect(rate20.textContent).toContain(eur(15.25));
    expect(rate20.textContent).toContain(eur(3.05));
  });

  it("lists the transactions with number, time, kind, amount and person; rows link to the details", async () => {
    open();
    const table = await screen.findByRole("table", { name: "Buchungen" });
    const saleRow = within(table).getByRole("row", { name: /Verkauf/ });
    expect(saleRow.textContent).toContain("10:15");
    expect(saleRow.textContent).toContain(eur(28.2));
    expect(saleRow.textContent).toContain("Erika Muster");
    const link = within(saleRow).getByRole("link", { name: "2" });
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER_ID}/buchungen/${SALE_ID}`);
  });

  it("tags a cancelled sale as Storniert, not the cancellation itself", async () => {
    open();
    const table = await screen.findByRole("table", { name: "Buchungen" });
    expect(within(table).getByRole("row", { name: /Verkauf/ }).textContent).toContain("Storniert");
    expect(within(table).getByRole("row", { name: /Storno/ }).textContent).not.toContain(
      "Storniert",
    );
  });

  it("requests the open day without a date", async () => {
    const fetchMock = open();
    await screen.findByRole("heading", { level: 1 });
    expect(overviewQueries(fetchMock)[0]?.date).toBeUndefined();
  });

  it("requests and names another day for ?datum=", async () => {
    const closedDay = overviewOf({
      day: { ...overviewOf().day!, date: "2026-11-13", status: "closed" },
    });
    const fetchMock = open(`/kassa/${REGISTER_ID}/uebersicht?datum=2026-11-13`, closedDay);
    expect(await screen.findByText("Kassentag 13.11.2026")).toBeTruthy();
    expect(overviewQueries(fetchMock).at(-1)?.date).toBe("2026-11-13");
  });

  it("pages the transactions by 50 and requests the next page", async () => {
    const user = userEvent.setup();
    const fetchMock = open(
      undefined,
      overviewOf({ transactions: [sale], totalCount: 120, page: 1 }),
    );
    const pagination = await screen.findByRole("navigation", { name: "Seitennavigation" });
    await user.click(within(pagination).getByRole("button", { name: "Weiter" }));
    await waitFor(() => expect(overviewQueries(fetchMock).at(-1)?.page).toBe("2"));
  });

  it("reads the page from the address and requests it", async () => {
    const { fetchMock } = openRouter(
      `/kassa/${REGISTER_ID}/uebersicht?page=3`,
      overviewOf({ transactions: [sale], totalCount: 120, page: 3 }),
    );
    await screen.findByRole("navigation", { name: "Seitennavigation" });
    expect(overviewQueries(fetchMock).at(-1)?.page).toBe("3");
  });

  it("writes the page to the address, replacing the history entry, and leaves page 1 out", async () => {
    const user = userEvent.setup();
    const { router } = openRouter(
      undefined,
      overviewOf({ transactions: [sale], totalCount: 120, page: 1 }),
    );
    const pagination = await screen.findByRole("navigation", { name: "Seitennavigation" });
    await user.click(within(pagination).getByRole("button", { name: "Weiter" }));
    await waitFor(() => expect(router.state.location.search).toContain("page=2"));
    expect(router.state.historyAction).toBe("REPLACE");
    expect(router.state.location.search).toContain("page=2");
  });

  it("keeps the day in the address when the page changes and drops the page on page 1", async () => {
    const user = userEvent.setup();
    const closedDay = overviewOf({
      day: { ...overviewOf().day!, date: "2026-11-13", status: "closed" },
      transactions: [sale],
      totalCount: 120,
      page: 2,
    });
    const { router, fetchMock } = openRouter(
      `/kassa/${REGISTER_ID}/uebersicht?datum=2026-11-13&page=2`,
      closedDay,
    );
    const pagination = await screen.findByRole("navigation", { name: "Seitennavigation" });
    await user.click(within(pagination).getByRole("button", { name: "Zurück" }));
    await waitFor(() => expect(router.state.location.search).not.toContain("page="));
    expect(router.state.location.search).toContain("datum=2026-11-13");
    expect(overviewQueries(fetchMock).at(-1)).toEqual({ date: "2026-11-13", page: "1" });
  });

  it("shows withdrawals, returns and cancellations with their minus sign", async () => {
    open();
    await screen.findByRole("heading", { level: 1 });
    expect(figure("Entnahmen")).toMatch(/^-/);
    expect(figure(/^Stornos/)).toMatch(/^-/);
    expect(figure("Einlagen")).not.toMatch(/^-/);
  });

  it("shows the day closed as text, the day status as text too", async () => {
    open(
      undefined,
      overviewOf({ dayStatus: "closed", day: { ...overviewOf().day!, status: "closed" } }),
    );
    expect(await screen.findByText("Tag abgeschlossen")).toBeTruthy();
  });

  it("shows the state of a register that does not exist", async () => {
    open(`/kassa/00000000-0000-0000-0000-00000000dead/uebersicht`);
    expect(await screen.findByRole("alert")).toBeTruthy();
  });

  it("sets the document title to Übersicht with the register name", async () => {
    open();
    await screen.findByRole("heading", { level: 1 });
    expect(document.title).toBe("Übersicht Kasse 1 – KILIAN");
  });

  it("has no axe violations", async () => {
    open();
    await screen.findByRole("heading", { level: 1 });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
