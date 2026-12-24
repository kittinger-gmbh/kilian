// Feature 012 (T098): the closing confirmation names the monthly or yearly receipt the closing created. Its print is followed
// first (`receiptPrint` of `closeDay`'s `periodReceipt`); the day then reads "Tag {Datum} abgeschlossen." with "Monatsbeleg
// {Monat} gedruckt." / "Jahresbeleg {Jahr} gedruckt.", or with the usual print error text. Contract: ui-routes.md "Kassa: day
// closing review and count" (closing outcome) and openapi `closeDay`.
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DayClosingPage } from "../../../src/sections/pos/DayClosingPage";
import { t } from "../../../src/i18n/de";
import { REGISTER_ID, cashier, json, renderRoutes, setLayout } from "./posTestUtils";
import { closingOf, goToCount, overviewOf, serveClosing } from "./closingTestUtils";

const routes = [
  {
    path: "/kassa/:id/tagesabschluss",
    element: (
      <main>
        <DayClosingPage />
      </main>
    ),
  },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
];

const TX = "0195f6a0-0000-7000-8000-0000000000d1";
const PRINT_ID = "0195f6a0-0000-7000-8000-0000000000d2";

type PeriodReceipt = {
  kind: "monthly" | "yearly";
  month: string;
  transactionId: string;
  receiptPrint: { id: string; outcome: string } | null;
};

/**
 * Serves the closing endpoints; the closing answers with `periodReceipt`, and `GET …/receipt-prints/{id}` answers `print`.
 * The closing requests go through the closing server, so `closeRequests` on the returned mock still works.
 */
function serveClosingWith(periodReceipt: PeriodReceipt, print: Record<string, unknown>) {
  const closing = serveClosing({
    overviews: [overviewOf({ balance: 165.6, lastNumber: 4 })],
    close: () => json(201, { ...closingOf({ counted: 165.6, expected: 165.6 }), periodReceipt }),
  });
  const fetchMock = vi.fn((url: string, init?: RequestInit) => {
    if (new URL(url, "http://localhost").pathname.includes("/receipt-prints/")) {
      return Promise.resolve(json(200, print));
    }
    return closing(url, init);
  });
  vi.stubGlobal("fetch", fetchMock);
  return fetchMock;
}

/** Counts the total to the target and closes the day; returns the router. */
async function closeDay(user: ReturnType<typeof userEvent.setup>) {
  const router = renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);
  await screen.findByRole("heading", { name: /Tagesabschluss/ });
  await goToCount(user);
  await user.click(screen.getByRole("radio", { name: "Gesamtbetrag" }));
  await user.clear(screen.getByRole("textbox", { name: "Gezählter Betrag" }));
  await user.type(screen.getByRole("textbox", { name: "Gezählter Betrag" }), "165,60");
  await user.click(screen.getByRole("button", { name: t("pos.closing.submit") }));
  return router;
}

/** The status text the closing handed to the selection page. */
const handedOver = (router: ReturnType<typeof renderRoutes>) =>
  (router.state.location.state as { statusMessage?: { text: string } } | null)?.statusMessage?.text;

const dayDone = t("pos.closing.done", { date: "14.11.2026" });

beforeEach(() => {
  setLayout(false);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("day closing with a period receipt (T098)", () => {
  it("says 'Monatsbeleg {Monat} gedruckt.' once the monthly receipt is printed", async () => {
    const user = userEvent.setup();
    serveClosingWith(
      {
        kind: "monthly",
        month: "2026-11-01",
        transactionId: TX,
        receiptPrint: { id: PRINT_ID, outcome: "queued" },
      },
      {
        outcome: "sent",
        variant: "original",
        fiscal: { status: "signed", receiptNumber: "KASSE1-9" },
      },
    );

    const router = await closeDay(user);

    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    expect(handedOver(router)).toBe(
      `${dayDone} ${t("pos.closing.monthReceipt", { month: "November 2026" })}`,
    );
  });

  it("says 'Jahresbeleg {Jahr} gedruckt.' for a yearly receipt", async () => {
    const user = userEvent.setup();
    serveClosingWith(
      {
        kind: "yearly",
        month: "2026-12-01",
        transactionId: TX,
        receiptPrint: { id: PRINT_ID, outcome: "queued" },
      },
      {
        outcome: "sent",
        variant: "original",
        fiscal: { status: "signed", receiptNumber: "KASSE1-10" },
      },
    );

    const router = await closeDay(user);

    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    expect(handedOver(router)).toBe(`${dayDone} ${t("pos.closing.yearReceipt", { year: "2026" })}`);
  });

  it("shows the usual print error when the receipt is not printed, and no 'gedruckt' for it", async () => {
    const user = userEvent.setup();
    serveClosingWith(
      {
        kind: "monthly",
        month: "2026-11-01",
        transactionId: TX,
        receiptPrint: { id: PRINT_ID, outcome: "queued" },
      },
      { outcome: "failed", reason: "paperOut", variant: "original", fiscal: {} },
    );

    const router = await closeDay(user);

    await waitFor(() => expect(router.state.location.pathname).toBe("/kassa"));
    expect(handedOver(router)).toBe(`${dayDone} ${t("receipts.print.paperOut")}`);
    expect(handedOver(router)).not.toContain("Monatsbeleg");
  });
});
