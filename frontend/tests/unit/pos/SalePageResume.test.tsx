// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Resume" (FR-026), "Payment step" (lock), "Accessibility".
// Opening /kassa/:id asks for the register's current card payment first: an active one restores the basket and the panel,
// an ended one of the last 10 minutes is shown once per device (sessionStorage `kilian.pos.cardSeen.<id>`).
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SalePage } from "../../../src/sections/pos/SalePage";
import { REGISTER_1, REGISTER_ID, eur, json, renderRoutes, setLayout } from "./posTestUtils";
import { CUSTOMER_ERIKA_ID, ERIKA } from "./customerTestUtils";
import {
  PAYMENT_ID,
  cardPayment,
  serveCard,
  settledSale,
  storedSale,
  terminal,
  tick,
} from "./cardTestUtils";

const SCAN_LABEL = "Barcode scannen oder Artikel suchen";
const routes = [
  {
    path: "/kassa/:id",
    element: (
      <main>
        <SalePage />
      </main>
    ),
  },
  { path: "/kassa", element: <main>Kassenauswahl</main> },
];
const registers = [{ ...REGISTER_1, cardTerminal: terminal() }];

function open(current: ReturnType<typeof cardPayment> | null) {
  setLayout(false);
  const served = serveCard({ registers, current });
  const router = renderRoutes(routes, `/kassa/${REGISTER_ID}`);
  return { ...served, router };
}

const seenKey = `kilian.pos.cardSeen.${PAYMENT_ID}`;
const followedKey = `kilian.pos.cardFollowed.${PAYMENT_ID}`;

beforeEach(() => {
  sessionStorage.clear();
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("opening the sales screen", () => {
  it("shows the normal screen without a current payment", async () => {
    open(null);
    expect(await screen.findByRole("textbox", { name: SCAN_LABEL })).toBeTruthy();
    expect(screen.queryAllByTestId("basket-line")).toHaveLength(0);
  });

  it("restores the basket and the panel of an active payment", async () => {
    open(cardPayment({ sale: storedSale() }));
    expect(
      await screen.findByText("Bitte Karte an das Terminal halten oder einstecken."),
    ).toBeTruthy();
    expect(document.body.textContent).toContain(eur(9.9));
    expect(document.body.textContent).toContain("Terminal: Terminal Laden");
    // The basket is part of the locked page: no scan field, no pay button.
    expect(screen.queryByRole("textbox", { name: SCAN_LABEL })).toBeNull();
    expect(screen.queryByRole("button", { name: "Bezahlen" })).toBeNull();
  });

  // The restored sale opens on the payment step; the customer bar sits in the basket step, shown after "Zurück".
  const failedWithCustomer = () =>
    cardPayment({
      status: "failed",
      active: false,
      progress: null,
      failureCode: "declined",
      sale: {
        ...storedSale(),
        customer: { id: CUSTOMER_ERIKA_ID, discountPercent: 10, discountLevelName: "Stammkunde" },
      } as unknown as ReturnType<typeof storedSale>,
    });

  it("names the restored customer from the customer lookup", async () => {
    const { server } = open(failedWithCustomer());
    server.customerRead = () => json(200, { ...ERIKA, number: 1, status: "active" });
    await userEvent.click(await screen.findByRole("button", { name: "Zurück" }));
    expect(await screen.findByText("Erika Muster")).toBeTruthy();
    expect(server.customerReads).toEqual([CUSTOMER_ERIKA_ID]);
  });

  it("keeps the fallback name and the payment when the customer lookup fails", async () => {
    const { server } = open(failedWithCustomer());
    await waitFor(() => expect(server.customerReads).toEqual([CUSTOMER_ERIKA_ID]));
    await userEvent.click(await screen.findByRole("button", { name: "Zurück" }));
    expect(await screen.findByText("Kunde")).toBeTruthy();
  });

  it("follows the restored payment to its success: status text, empty basket, scan field focused", async () => {
    const { server } = open(cardPayment({ sale: storedSale() }));
    await screen.findByText("Bitte Karte an das Terminal halten oder einstecken.");

    server.current = cardPayment({
      status: "succeeded",
      active: false,
      progress: null,
      sale: settledSale(7),
    });
    await tick(1_000);

    await waitFor(() =>
      expect(document.body.textContent).toContain(
        `Verkauf 7 über ${eur(9.9)} abgeschlossen (Karte).`,
      ),
    );
    const field = await screen.findByRole("textbox", { name: SCAN_LABEL });
    expect(screen.queryAllByTestId("basket-line")).toHaveLength(0);
    await waitFor(() => expect(document.activeElement).toBe(field));
  });

  it("guards leaving the page while the payment is active", async () => {
    const { router } = open(cardPayment({ sale: storedSale() }));
    await screen.findByText("Bitte Karte an das Terminal halten oder einstecken.");

    await router.navigate("/kassa");
    const dialog = await screen.findByRole("alertdialog", { name: "Kartenzahlung läuft" });
    expect(dialog.textContent).toContain(
      "Bitte das Ergebnis der Kartenzahlung abwarten, bevor die Seite verlassen wird.",
    );
    expect(router.state.location.pathname).toBe(`/kassa/${REGISTER_ID}`);
  });

  it("shows no sale message for a settled payment this tab never followed (other device, new tab)", async () => {
    open(cardPayment({ status: "succeeded", active: false, progress: null, sale: settledSale(7) }));
    await screen.findByTestId("scan-input").catch(() => undefined);
    await vi.advanceTimersByTimeAsync(500);
    expect(document.body.textContent).not.toContain("abgeschlossen (Karte)");
  });

  it("shows an ended successful payment once, with an empty basket", async () => {
    sessionStorage.setItem(followedKey, "1");
    open(cardPayment({ status: "succeeded", active: false, progress: null, sale: settledSale(7) }));
    await waitFor(() =>
      expect(document.body.textContent).toContain(
        `Verkauf 7 über ${eur(9.9)} abgeschlossen (Karte).`,
      ),
    );
    expect(screen.queryAllByTestId("basket-line")).toHaveLength(0);
    expect(sessionStorage.getItem(seenKey)).not.toBeNull();
  });

  it("shows an ended failed payment once as a banner over the restored basket", async () => {
    open(
      cardPayment({
        status: "failed",
        active: false,
        progress: null,
        failureCode: "declined",
        sale: storedSale(),
      }),
    );
    const message = await screen.findByText(/Die Kartenzahlung wurde nicht durchgeführt\./);
    expect(message.closest('[role="alert"]')).not.toBeNull();
    expect(document.body.textContent).toContain(`Zu zahlen ${eur(9.9)}`);
    expect(screen.getByRole("radio", { name: "Karte" })).toBeTruthy();
    expect(sessionStorage.getItem(seenKey)).not.toBeNull();
  });

  it("does not show an ended payment again on this device", async () => {
    sessionStorage.setItem(seenKey, "1");
    open(cardPayment({ status: "succeeded", active: false, progress: null, sale: settledSale(7) }));
    expect(await screen.findByRole("textbox", { name: SCAN_LABEL })).toBeTruthy();
    expect(document.body.textContent).not.toContain("abgeschlossen (Karte)");
  });

  it("has no axe violations with the resumed panel", async () => {
    open(cardPayment({ sale: storedSale() }));
    await screen.findByText("Bitte Karte an das Terminal halten oder einstecken.");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
