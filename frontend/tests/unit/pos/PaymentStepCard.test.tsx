// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Payment step (extends 010)" and "Accessibility",
// design-guidelines section 3r, research R4 (polling), R5 (the sale travels with the start), R8 (terminal status).
// The harness keeps the basket in a reducer like the sales page and reports the lock of the card payment.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useReducer } from "react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { PaymentStep } from "../../../src/sections/pos/PaymentStep";
import { basketReducer, type BasketState } from "../../../src/sections/pos/basketReducer";
import {
  EAN_KERZE,
  KERZE_ID,
  REGISTER_ID,
  eur,
  json,
  renderWithAuth,
  saleRequests,
} from "./posTestUtils";
import {
  CARD_SALE_ID,
  PAYMENT_ID,
  cardPayment,
  paymentPolls,
  serveCard,
  settledSale,
  settle,
  terminal,
  tick,
  type CardPayment,
  type CardTerminalSummary,
} from "./cardTestUtils";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

function basket(countTenths = 10, lineDiscountCents = 0): BasketState {
  return {
    lines: [
      {
        id: "l1",
        articleId: KERZE_ID,
        name: "Stumpenkerze rot",
        ean: EAN_KERZE,
        unitPriceCents: 990,
        countTenths,
        lineDiscountCents,
      },
    ],
    discount: null,
  };
}

interface HarnessProps {
  start: BasketState;
  cardTerminal: CardTerminalSummary | null;
  checked?: boolean;
  resume?: { saleId: string; payment: CardPayment; etag: string | null };
  onSold: (message: string, change?: number, receipt?: unknown) => void;
  onCardActiveChange: (active: boolean) => void;
}

function Harness({
  start,
  cardTerminal,
  checked,
  resume,
  onSold,
  onCardActiveChange,
}: HarnessProps) {
  const [state, dispatch] = useReducer(basketReducer, start);
  return (
    <main>
      <p data-testid="basket-count">{state.lines.length}</p>
      <PaymentStep
        registerId={REGISTER_ID}
        state={state}
        dispatch={dispatch}
        onBack={() => {}}
        onSold={onSold}
        cardTerminal={cardTerminal}
        cardTerminalChecked={checked}
        resume={resume}
        onCardActiveChange={onCardActiveChange}
      />
    </main>
  );
}

function renderStep(
  options: {
    basketState?: BasketState;
    cardTerminal?: CardTerminalSummary | null;
    checked?: boolean;
    resume?: HarnessProps["resume"];
  } = {},
) {
  const onSold = vi.fn<(message: string, change?: number, receipt?: unknown) => void>();
  const onCardActiveChange = vi.fn<(active: boolean) => void>();
  const view = renderWithAuth(
    <Harness
      start={options.basketState ?? basket()}
      cardTerminal={options.cardTerminal === undefined ? terminal() : options.cardTerminal}
      checked={options.checked}
      resume={options.resume}
      onSold={onSold}
      onCardActiveChange={onCardActiveChange}
    />,
  );
  return { onSold, onCardActiveChange, unmount: view.unmount };
}

const user = () => userEvent.setup({ delay: null });
const text = () => document.body.textContent ?? "";
const card = () => screen.getByRole("radio", { name: "Karte" });
const startButton = () => screen.getByRole("button", { name: "Kartenzahlung starten" });
const basketCount = () => screen.getByTestId("basket-count").textContent;

async function chooseCard(u: ReturnType<typeof user>) {
  await u.click(card());
}

async function startPayment(u: ReturnType<typeof user>) {
  await chooseCard(u);
  await u.click(startButton());
  await settle();
}

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("method control", () => {
  it("offers only Bar without a terminal", () => {
    serveCard({ terminal: null });
    renderStep({ cardTerminal: null });
    expect(screen.getByRole("radio", { name: "Bar" })).toBeTruthy();
    expect(screen.queryByRole("radio", { name: "Karte" })).toBeNull();
    expect(screen.queryByRole("radio", { name: "Bar + Karte" })).toBeNull();
  });

  it("offers Bar and Karte with a terminal, Bar selected", () => {
    serveCard();
    renderStep();
    expect(screen.getByRole("radio", { name: "Bar" }).getAttribute("aria-checked")).toBe("true");
    expect(card().getAttribute("aria-checked")).toBe("false");
    expect((card() as HTMLButtonElement).disabled).toBe(false);
  });

  it("hides Karte for a total of 0,00 € and for a payout", () => {
    serveCard();
    renderStep({ basketState: basket(10, 990) });
    expect(screen.queryByRole("radio", { name: "Karte" })).toBeNull();
  });

  it("hides Karte for a payout", () => {
    serveCard();
    renderStep({ basketState: basket(-10) });
    expect(screen.queryByRole("radio", { name: "Karte" })).toBeNull();
  });

  it.each([
    ["offline", "Kartenterminal nicht erreichbar"],
    ["lockInactive", "Menüsperre des Kartenterminals nicht aktiv"],
    ["inactive", "Kartenterminal deaktiviert"],
    ["busyUnclear", "Kartenterminal blockiert: Ergebnis einer Kartenzahlung unklar"],
  ] as const)("disables Karte for %s and shows the reason as text", (status, reason) => {
    serveCard({ terminal: terminal(status) });
    renderStep({ cardTerminal: terminal(status) });
    expect((card() as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByText(reason).closest('[role="status"]')).not.toBeNull();
  });

  it("keeps Karte enabled for a busy terminal and shows the hint", () => {
    serveCard({ terminal: terminal("busy") });
    renderStep({ cardTerminal: terminal("busy") });
    expect((card() as HTMLButtonElement).disabled).toBe(false);
    expect(text()).toContain("Kartenterminal ist gerade beschäftigt");
  });

  it("shows no reason and keeps Karte enabled for an online terminal whatever its menu lock state is", () => {
    // A terminal with an unavailable or unknown lock is `online` for the register (R17): no suffix, no hint.
    serveCard({ terminal: terminal("online") });
    renderStep({ cardTerminal: terminal("online") });
    expect((card() as HTMLButtonElement).disabled).toBe(false);
    expect(text()).not.toContain("Menüsperre");
    expect(text()).not.toContain("Kartenterminal");
  });

  it("shows no reason for an online terminal", () => {
    serveCard();
    renderStep();
    expect(text()).not.toContain("Kartenterminal");
  });

  it("shows a terminal that is not yet confirmed as being checked, and offers Karte once it is", () => {
    serveCard();
    const first = renderStep({ cardTerminal: terminal("offline"), checked: false });
    expect((card() as HTMLButtonElement).disabled).toBe(true);
    expect(text()).toContain("Kartenterminal wird geprüft");
    expect(text()).not.toContain("nicht erreichbar");
    first.unmount();

    renderStep({ cardTerminal: terminal("online"), checked: true });
    expect((card() as HTMLButtonElement).disabled).toBe(false);
    expect(text()).not.toContain("Kartenterminal");
  });

  it("selecting Karte shows the amount for the card and replaces the cash fields", async () => {
    serveCard();
    renderStep();
    await chooseCard(user());
    expect(text()).toContain(`Zu zahlen ${eur(9.9)}`);
    expect(text()).toContain(`Mit Karte: ${eur(9.9)}`);
    expect(startButton().getAttribute("data-touch")).toBe("primary");
    expect(screen.queryByRole("button", { name: /^Gegeben/ })).toBeNull();
    expect(screen.queryByRole("button", { name: "Verkauf abschließen" })).toBeNull();
  });
});

describe("starting a card payment", () => {
  it("posts the sale with cashPart 0 and the client sale id", async () => {
    const { server } = serveCard();
    renderStep();
    await startPayment(user());

    expect(server.starts).toHaveLength(1);
    const [body] = server.starts;
    expect(body).toMatchObject({
      cashPart: 0,
      sale: {
        discount: null,
        lines: [{ articleId: KERZE_ID, count: 1, unitPrice: 9.9, lineDiscount: 0 }],
      },
    });
    expect(body!.sale.id).toMatch(UUID);
  });

  it("shows the panel instead of the step and locks the page while the payment is active", async () => {
    serveCard();
    const { onCardActiveChange } = renderStep();
    await startPayment(user());

    expect(screen.getByText("Bitte Karte an das Terminal halten oder einstecken.")).toBeTruthy();
    expect(text()).toContain(`Terminal: ${terminal().name}`);
    expect(screen.queryByRole("radio")).toBeNull();
    expect(screen.queryByRole("button", { name: "Zurück" })).toBeNull();
    expect(onCardActiveChange).toHaveBeenLastCalledWith(true);
  });

  it("shows the starting text while the request is out", async () => {
    const { server } = serveCard();
    server.startAnswer = () => new Promise<Response>(() => {});
    const { onCardActiveChange } = renderStep();
    await startPayment(user());
    expect(screen.getByText("Betrag wird an das Terminal gesendet …")).toBeTruthy();
    expect(onCardActiveChange).toHaveBeenLastCalledWith(true);
  });

  it("follows the payment every second and shows the progress", async () => {
    const { server, fetchMock } = serveCard();
    renderStep();
    await startPayment(user());

    server.current = cardPayment({ progress: "waitingForPin" });
    await tick(1_000);
    expect(screen.getByText("Bitte PIN am Terminal eingeben.")).toBeTruthy();
    server.current = cardPayment({ progress: "processing" });
    await tick(1_000);
    expect(screen.getByText("Zahlung wird verarbeitet …")).toBeTruthy();
    expect(paymentPolls(fetchMock)).toBe(2);
  });

  it("shows timingOut and unclear as the server reports them", async () => {
    const { server } = serveCard();
    renderStep();
    await startPayment(user());

    server.current = cardPayment({ status: "timingOut", progress: null });
    await tick(1_000);
    expect(screen.getByText("Die Zahlung dauert zu lange und wird abgebrochen …")).toBeTruthy();
    server.current = cardPayment({ status: "unclear", progress: null });
    await tick(1_000);
    expect(text()).toContain("Das Ergebnis der Kartenzahlung ist noch unklar.");
    expect(text()).toContain("Es wird weiter bei SumUp nachgefragt.");
  });

  it("on success hands the transaction and the automatic print to onSold (feature 012)", async () => {
    const { server } = serveCard();
    const { onSold } = renderStep();
    await startPayment(user());

    server.current = cardPayment({
      status: "succeeded",
      active: false,
      progress: null,
      sale: settledSale(7),
      transactionId: CARD_SALE_ID,
      receiptPrint: { id: "0195f6a0-0000-7000-8000-0000000000bb", outcome: "queued" },
    });
    await tick(1_000);

    expect(onSold).toHaveBeenCalledTimes(1);
    expect(onSold).toHaveBeenCalledWith(
      `Verkauf 7 über ${eur(9.9)} abgeschlossen (Karte).`,
      undefined,
      { transactionId: CARD_SALE_ID, printId: "0195f6a0-0000-7000-8000-0000000000bb" },
    );
  });

  it("a payment that was unclear and then succeeded is not printed: late confirmation with 'Beleg nicht gedruckt.'", async () => {
    const { server } = serveCard();
    const { onSold } = renderStep();
    await startPayment(user());

    server.current = cardPayment({ status: "unclear", progress: null });
    await tick(1_000);
    server.current = cardPayment({
      status: "succeeded",
      active: false,
      progress: null,
      sale: settledSale(7),
      transactionId: CARD_SALE_ID,
      receiptPrint: null,
    });
    await tick(1_000);

    expect(onSold).toHaveBeenCalledWith(
      `Kartenzahlung nachträglich bestätigt. Verkauf 7 über ${eur(9.9)} abgeschlossen. Beleg nicht gedruckt.`,
      undefined,
      { transactionId: CARD_SALE_ID, printId: null },
    );
    expect(basketCount()).toBe("0");
  });

  it("warns about a Bondrucker that is not ready above 'Kartenzahlung starten', which stays enabled", async () => {
    serveCard();
    const view = renderWithAuth(
      <PaymentStep
        registerId={REGISTER_ID}
        state={basket()}
        dispatch={() => {}}
        onBack={() => {}}
        onSold={() => {}}
        cardTerminal={terminal()}
        printerReady={false}
      />,
    );
    await user().click(card());
    const warning = screen.getByText(
      "Bondrucker nicht bereit – der Beleg kann nicht gedruckt werden.",
    );
    expect(
      warning.compareDocumentPosition(startButton()) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect(startButton().hasAttribute("disabled")).toBe(false);
    view.unmount();
  });

  it("on success reports the sale with (Karte), empties the basket and unlocks", async () => {
    const { server, fetchMock } = serveCard();
    const { onSold, onCardActiveChange } = renderStep();
    await startPayment(user());

    server.current = cardPayment({
      status: "succeeded",
      active: false,
      progress: null,
      sale: settledSale(7),
    });
    await tick(1_000);

    expect(onSold).toHaveBeenCalledWith(`Verkauf 7 über ${eur(9.9)} abgeschlossen (Karte).`);
    expect(basketCount()).toBe("0");
    expect(onCardActiveChange).toHaveBeenLastCalledWith(false);
    const polls = paymentPolls(fetchMock);
    await tick(5_000);
    expect(paymentPolls(fetchMock)).toBe(polls);
  });

  it("remembers an ended payment as seen on this device", async () => {
    const { server } = serveCard();
    sessionStorage.clear();
    renderStep();
    await startPayment(user());
    server.current = cardPayment({
      status: "succeeded",
      active: false,
      progress: null,
      sale: settledSale(7),
    });
    await tick(1_000);
    expect(sessionStorage.getItem(`kilian.pos.cardSeen.${PAYMENT_ID}`)).not.toBeNull();
  });
});

describe("outcomes without a sale", () => {
  it.each([
    [
      "declined",
      { status: "failed", failureCode: "declined" },
      "alert",
      "Die Kartenzahlung wurde nicht durchgeführt. Bitte erneut versuchen oder eine andere Zahlungsart wählen.",
    ],
    [
      "aborted",
      { status: "aborted", failureCode: "aborted" },
      "status",
      "Die Kartenzahlung wurde abgebrochen.",
    ],
    [
      "timedOut",
      { status: "timedOut", failureCode: "timedOut" },
      "alert",
      "Die Kartenzahlung hat zu lange gedauert und wurde abgebrochen. Bitte erneut versuchen.",
    ],
    [
      "resolvedFailed",
      { status: "resolvedFailed", failureCode: "resolvedFailed" },
      "status",
      "Die Kartenzahlung wurde als fehlgeschlagen markiert.",
    ],
  ] as const)(
    "%s: back to the step with the basket, a banner and the focus on it",
    async (_name, over, role, message) => {
      const { server } = serveCard();
      const { onSold, onCardActiveChange } = renderStep();
      await startPayment(user());

      server.current = cardPayment({ ...over, active: false, progress: null });
      await tick(1_000);

      const banner = screen.getByRole(role);
      expect(banner.textContent).toContain(message);
      expect(document.activeElement).toBe(banner);
      expect(basketCount()).toBe("1");
      expect(onSold).not.toHaveBeenCalled();
      expect(onCardActiveChange).toHaveBeenLastCalledWith(false);
      expect(card()).toBeTruthy();
      expect(text()).toContain(`Zu zahlen ${eur(9.9)}`);
    },
  );

  it("lets the cashier retry with Bar after a decline, with the same sale id", async () => {
    const { server, fetchMock } = serveCard();
    const u = user();
    const { onSold } = renderStep();
    await startPayment(u);
    server.current = cardPayment({ status: "failed", failureCode: "declined", active: false });
    await tick(1_000);

    // the sale endpoint answers the cash sale
    fetchMock.mockClear();
    await u.click(screen.getByRole("radio", { name: "Bar" }));
    await u.click(screen.getByRole("button", { name: "Verkauf abschließen" }));
    await waitFor(() => expect(onSold).toHaveBeenCalledTimes(1));
    expect(saleRequests(fetchMock as never)[0]!.id).toBe(server.starts[0]!.sale.id);
    expect(onSold.mock.calls[0]![0]).toBe(`Verkauf 2 über ${eur(9.9)} abgeschlossen.`);
  });

  it("retries the card with the same sale id after a decline", async () => {
    const { server } = serveCard();
    const u = user();
    renderStep();
    await startPayment(u);
    server.current = cardPayment({ status: "failed", failureCode: "declined", active: false });
    await tick(1_000);

    await chooseCard(u);
    await u.click(startButton());
    await settle();
    expect(server.starts).toHaveLength(2);
    expect(server.starts[1]!.sale.id).toBe(server.starts[0]!.sale.id);
  });
});

describe("start refusals", () => {
  it.each([
    [
      "terminalOffline",
      "Das Kartenterminal ist nicht erreichbar. Bitte prüfen, ob es eingeschaltet und mit dem WLAN verbunden ist, oder bar kassieren.",
    ],
    [
      "terminalBusy",
      "Das Kartenterminal ist gerade mit einer anderen Zahlung beschäftigt. Bitte kurz warten und erneut versuchen.",
    ],
    [
      "serviceUnavailable",
      "Die Kartenzahlung ist gerade nicht möglich. Bitte bar kassieren oder später erneut versuchen.",
    ],
    [
      "configuration",
      "Die Kartenzahlung ist nicht richtig eingerichtet. Bitte einen Admin verständigen.",
    ],
    ["menuLockInactive", "Menüsperre des Kartenterminals nicht aktiv"],
  ])("%s stays on the step with an error banner", async (code, message) => {
    const { server } = serveCard();
    server.startAnswer = () => json(409, { code });
    const { onCardActiveChange } = renderStep();
    await startPayment(user());

    expect(screen.getByRole("alert").textContent).toContain(message);
    expect(card().getAttribute("aria-checked")).toBe("true");
    expect(startButton()).toBeTruthy();
    expect(basketCount()).toBe("1");
    expect(onCardActiveChange).toHaveBeenLastCalledWith(false);
  });

  it("shows a 010 refusal in the dialog of 010", async () => {
    const { server } = serveCard();
    server.startAnswer = () => json(409, { code: "dayClosed" });
    renderStep();
    await startPayment(user());
    const dialog = await screen.findByRole("alertdialog", { name: "Verkauf nicht möglich" });
    expect(dialog.textContent).toContain("Der Kassentag ist abgeschlossen.");
  });

  it("follows the running payment when the register already has one (cardPaymentRunning)", async () => {
    const { server } = serveCard();
    server.current = cardPayment({ progress: "waitingForPin" });
    server.startAnswer = () => json(409, { code: "cardPaymentRunning" });
    renderStep();
    await startPayment(user());
    await settle();
    expect(screen.getByText("Bitte PIN am Terminal eingeben.")).toBeTruthy();
  });
});

describe("resume", () => {
  it("opens with the panel for an active payment and follows it", async () => {
    const { server } = serveCard();
    server.current = cardPayment({ progress: "waitingForSignature" });
    const { onCardActiveChange } = renderStep({
      resume: { saleId: CARD_SALE_ID, payment: cardPayment(), etag: '"p0"' },
    });
    expect(screen.getByText("Bitte Karte an das Terminal halten oder einstecken.")).toBeTruthy();
    expect(onCardActiveChange).toHaveBeenLastCalledWith(true);
    await tick(1_000);
    expect(screen.getByText("Bitte am Terminal unterschreiben.")).toBeTruthy();
  });

  it("shows the banner of an ended failed payment with the step", () => {
    serveCard();
    renderStep({
      resume: {
        saleId: CARD_SALE_ID,
        payment: cardPayment({ status: "failed", active: false, failureCode: "declined" }),
        etag: null,
      },
    });
    expect(screen.getByRole("alert").textContent).toContain(
      "Die Kartenzahlung wurde nicht durchgeführt.",
    );
    expect(card()).toBeTruthy();
  });
});

describe("accessibility", () => {
  it("has no axe violations in the method control with a reason", async () => {
    serveCard({ terminal: terminal("offline") });
    renderStep({ cardTerminal: terminal("offline") });
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations with Karte chosen", async () => {
    serveCard();
    renderStep();
    await chooseCard(user());
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations in the panel and in the banner", async () => {
    const { server } = serveCard();
    renderStep();
    await startPayment(user());
    expect((await axe(document.body)).violations).toEqual([]);

    server.current = cardPayment({ status: "failed", failureCode: "declined", active: false });
    await tick(1_000);
    expect(within(document.body).getByRole("alert")).toBeTruthy();
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
