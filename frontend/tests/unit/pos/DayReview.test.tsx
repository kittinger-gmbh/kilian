// The review step of the day screen (feature 014): figures, tax table, the collapsed sections with count and total, the step to
// the count, the closed day and the redirect of the former overview address.
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DayClosingPage } from "../../../src/sections/pos/DayClosingPage";
import type { RegisterTransaction } from "../../../src/sections/pos/types";
import { REGISTER_ID, cashier, eur, renderRoutes, setLayout } from "./posTestUtils";
import { CLOSING_ID, closingOf, overviewOf, serveClosing } from "./closingTestUtils";

const routes = [
  {
    path: "/kassa/:id/tagesabschluss",
    element: (
      <main>
        <DayClosingPage />
      </main>
    ),
  },
  { path: "/kassa/:id/uebersicht", element: <main>Alt</main> },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
];

function tx(patch: Partial<RegisterTransaction> & Pick<RegisterTransaction, "number" | "kind">) {
  return {
    id: `0195f6a0-0000-7000-8000-00000000b${String(Number(patch.number)).padStart(3, "0")}`,
    recordedAt: new Date(2026, 10, 14, 9, Number(patch.number)).toISOString(),
    recordedBy: "Erika Muster",
    amount: 10,
    balanceAfter: 110,
    reason: null,
    lineCount: null,
    cancelledBy: null,
    cancels: null,
    paymentMethod: null,
    ...patch,
  } as RegisterTransaction;
}

function dayWithEntries() {
  const overview = overviewOf();
  overview.transactions = [
    tx({ number: 4, kind: "sale", amount: 40, paymentMethod: "cash" }),
    tx({ number: 3, kind: "withdrawal", amount: -5, reason: "Bank" }),
    tx({ number: 2, kind: "deposit", amount: 20, reason: "Wechselgeld" }),
    tx({ number: 1, kind: "deposit", amount: 10, reason: "Wechselgeld" }),
  ];
  return overview;
}

beforeEach(() => setLayout(false));
afterEach(() => vi.unstubAllGlobals());

const sectionButton = (name: RegExp) => screen.findByRole("button", { name });

describe("day review", () => {
  it("shows the figures and the four sections collapsed, with count and total in the heading", async () => {
    serveClosing({ overviews: [dayWithEntries()] });
    renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);

    expect(await screen.findByText("Umsatz nach Steuersatz")).toBeTruthy();
    const deposits = await sectionButton(/^Einlagen \(2\)/);
    expect(deposits.textContent).toContain("30,00");
    expect(deposits.getAttribute("aria-expanded")).toBe("false");
    expect((await sectionButton(/^Entnahmen \(1\)/)).textContent).toContain("5,00");
    expect((await sectionButton(/^Kartenzahlungen \(0\)/)).getAttribute("aria-expanded")).toBe(
      "false",
    );
    expect((await sectionButton(/^Belege \(1\)/)).getAttribute("aria-expanded")).toBe("false");
  });

  it("shows the calculation of the Soll-Kassastand, with the close button right after it", async () => {
    const overview = overviewOf({ balance: 165.6 });
    const figures = overview.day!.figures!;
    figures.cancellationsCount = 1;
    figures.cancellationsGross = -10;
    figures.deposits = 20;
    figures.withdrawals = -5;
    serveClosing({ overviews: [overview] });
    renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);

    const table = await screen.findByRole("table", { name: "Berechnung des Soll-Kassastands" });
    expect(
      within(table)
        .getAllByRole("row")
        .map((row) => row.textContent),
    ).toEqual([
      `Anfangsbestand${eur(100)}`,
      `+Umsatz brutto${eur(65.6)}`,
      `−Stornos (1)${eur(10)}`,
      `+Einlagen${eur(20)}`,
      `−Entnahmen${eur(5)}`,
      `=Soll-Kassastand${eur(165.6)}`,
    ]);
    const button = screen.getByRole("button", { name: "Tag abschließen" });
    expect(table.nextElementSibling?.contains(button)).toBe(true);
    // Everything else follows the button.
    const tax = screen.getByText("Umsatz nach Steuersatz");
    expect(button.compareDocumentPosition(tax) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("opening a section lists its entries with the details link", async () => {
    const user = userEvent.setup();
    serveClosing({ overviews: [dayWithEntries()] });
    renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);

    await user.click(await sectionButton(/^Einlagen/));
    const table = await screen.findByRole("table", { name: "Einlagen" });
    expect(
      within(table)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["2", "1"]);
    expect(table.textContent).toContain("Wechselgeld");

    await user.click(await sectionButton(/^Belege/));
    const receipts = await screen.findByRole("table", { name: "Belege" });
    expect(within(receipts).getAllByRole("link")).toHaveLength(1);
    expect(receipts.textContent).toContain("Bar");
  });

  it("has no axe violations with the review open", async () => {
    const user = userEvent.setup();
    serveClosing({ overviews: [dayWithEntries()] });
    renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);
    await user.click(await sectionButton(/^Einlagen/));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("Tag abschließen leads to the count, and Zurück zur Übersicht keeps the entered total", async () => {
    const user = userEvent.setup();
    serveClosing({ overviews: [overviewOf({ balance: 165.6 })] });
    renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);

    await user.click(await screen.findByRole("button", { name: "Tag abschließen" }));
    expect(screen.queryByRole("button", { name: /^Belege/ })).toBeNull();
    await user.click(screen.getByRole("radio", { name: "Gesamtbetrag" }));
    const total = screen.getByRole("textbox", { name: "Gezählter Betrag" });
    await user.clear(total);
    await user.type(total, "100");

    await user.click(screen.getByRole("button", { name: "Zurück zur Übersicht" }));
    expect(await sectionButton(/^Belege/)).toBeTruthy();
    await user.click(screen.getByRole("button", { name: "Tag abschließen" }));
    expect(
      (screen.getByRole("textbox", { name: "Gezählter Betrag" }) as HTMLInputElement).value,
    ).toBe("100");
  });

  it("shows a closed day read-only with the closing record and no count", async () => {
    serveClosing({
      overviews: [overviewOf({ dayState: "closed", dayStatus: "closed", closingId: CLOSING_ID })],
      closings: [closingOf()],
    });
    renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss?datum=2026-11-14`, cashier);

    expect(await screen.findByText(/abgeschlossen von Erika Muster/)).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Tag abschließen" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Tag wieder öffnen" })).toBeNull();
  });

  it("offers Tag wieder öffnen for today's latest closing and then shows the count", async () => {
    const user = userEvent.setup();
    serveClosing({
      overviews: [
        overviewOf({
          dayState: "closed",
          dayStatus: "closed",
          closingId: CLOSING_ID,
          canReopen: true,
        }),
        overviewOf(),
      ],
      closings: [closingOf({ canReopen: true })],
    });
    renderRoutes(routes, `/kassa/${REGISTER_ID}/tagesabschluss`, cashier);

    await user.click(await screen.findByRole("button", { name: "Tag wieder öffnen" }));
    await user.click(await screen.findByRole("button", { name: "Wieder öffnen" }));
    expect(await screen.findByRole("textbox", { name: "500 €" })).toBeTruthy();
  });

  it("redirects the former overview address to the day screen, keeping the day", async () => {
    serveClosing({ overviews: [overviewOf()] });
    const { routes: appRoutes } = await import("../../../src/routes");
    const router = renderRoutes(
      appRoutes,
      `/kassa/${REGISTER_ID}/uebersicht?datum=2026-11-13`,
      cashier,
    );
    await vi.waitFor(() =>
      expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_ID}/tagesabschluss`),
    );
    expect(router.state.location.search).toBe("?datum=2026-11-13");
  });
});
