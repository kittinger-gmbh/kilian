// Red until T075 (frontend/src/sections/pos/PaymentStep.tsx): the step is a stub that renders nothing.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Payment step", research R7 (quick selects), R8 (idempotency).
// The harness keeps the basket in a reducer like the sales page; the reducer is only used for the reset check.
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useReducer } from "react";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { PaymentStep } from "../../../src/sections/pos/PaymentStep";
import { basketReducer, type BasketState } from "../../../src/sections/pos/basketReducer";
import {
  EAN_KERZE,
  KERZE_ID,
  REGISTER_ID,
  eur,
  json,
  renderWithAuth,
  saleAnswer,
  saleRequests,
  servePos,
} from "./posTestUtils";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** One line: count 1 (10 tenths) of the Stumpenkerze at 9,90 €, with the given count and line discount. */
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

function Harness({
  start,
  onBack,
  onSold,
  printerReady,
}: {
  start: BasketState;
  onBack: () => void;
  onSold: (message: string, change?: number, receipt?: unknown) => void;
  printerReady?: boolean;
}) {
  const [state, dispatch] = useReducer(basketReducer, start);
  return (
    <main>
      <p data-testid="basket-count">{state.lines.length}</p>
      <PaymentStep
        registerId={REGISTER_ID}
        state={state}
        dispatch={dispatch}
        onBack={onBack}
        onSold={onSold}
        printerReady={printerReady}
      />
    </main>
  );
}

function renderStep(start: BasketState = basket(), printerReady?: boolean) {
  const onBack = vi.fn();
  const onSold = vi.fn<(message: string, change?: number, receipt?: unknown) => void>();
  renderWithAuth(
    <Harness start={start} onBack={onBack} onSold={onSold} printerReady={printerReady} />,
  );
  return { onBack, onSold };
}

const text = () => document.body.textContent ?? "";
const finalize = () => screen.getByRole("button", { name: "Verkauf abschließen" });
const basketCount = () => screen.getByTestId("basket-count").textContent;

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("payment step: amounts and method", () => {
  it("shows the amount due and the method Bar selected", () => {
    renderStep();
    expect(screen.getByRole("heading", { name: "Bezahlen" })).toBeTruthy();
    expect(text()).toContain(`Zu zahlen ${eur(9.9)}`);
    const bar = screen.getByRole("radio", { name: "Bar" });
    expect(bar.getAttribute("aria-checked")).toBe("true");
  });

  it("offers the quick selects of the total: Passend and the next bills", () => {
    renderStep();
    for (const name of ["Passend", "10 €", "20 €", "50 €", "100 €"]) {
      expect(screen.getByRole("button", { name })).toBeTruthy();
    }
  });

  it("shows the change of a quick select (100 € for 9,90 € is 90,10 €)", async () => {
    const user = userEvent.setup();
    renderStep();
    await user.click(screen.getByRole("button", { name: "100 €" }));
    expect(text()).toContain(`Rückgeld ${eur(90.1)}`);
  });

  it("refuses a given amount below the total: message and no finalize", async () => {
    const user = userEvent.setup();
    renderStep();
    await user.click(screen.getByRole("button", { name: /^Gegeben/ }));
    const pad = await screen.findByRole("dialog", { name: "Gegeben" });
    await user.click(within(pad).getByRole("button", { name: "5" }));
    await user.click(within(pad).getByRole("button", { name: "OK" }));

    expect(text()).toContain("Der gegebene Betrag ist kleiner als die Summe.");
    expect(finalize().hasAttribute("disabled")).toBe(true);
  });

  it("shows a payout for a negative total and no money fields", () => {
    renderStep(basket(-10));
    expect(text()).toContain(`Auszahlung ${eur(9.9)}`);
    expect(screen.queryByRole("button", { name: /^Gegeben/ })).toBeNull();
    expect(screen.queryByRole("button", { name: "Passend" })).toBeNull();
  });

  it("shows no money fields for a total of 0,00 and allows the sale", () => {
    renderStep(basket(10, 990));
    expect(text()).toContain(`Zu zahlen ${eur(0)}`);
    expect(screen.queryByRole("button", { name: /^Gegeben/ })).toBeNull();
    expect(screen.queryByRole("button", { name: "Passend" })).toBeNull();
    expect(finalize().hasAttribute("disabled")).toBe(false);
  });
});

describe("payment step: finalize", () => {
  it("sends one sale with a client id and reuses the same id on a retry", async () => {
    const user = userEvent.setup();
    let calls = 0;
    const fetchMock = servePos({
      sale: (body) => {
        calls += 1;
        return calls === 1
          ? Promise.reject(new TypeError("Failed to fetch"))
          : json(201, saleAnswer(body));
      },
    });
    renderStep();

    await user.click(screen.getByRole("button", { name: "10 €" }));
    await user.click(finalize());
    await waitFor(() => expect(saleRequests(fetchMock)).toHaveLength(1));
    await user.click(finalize());
    await waitFor(() => expect(saleRequests(fetchMock)).toHaveLength(2));

    const [first, second] = saleRequests(fetchMock);
    expect(first!.id).toMatch(UUID);
    expect(second!.id).toBe(first!.id);
    expect(first).toMatchObject({
      paymentMethod: "cash",
      given: 10,
      discount: null,
      lines: [{ articleId: KERZE_ID, count: 1, unitPrice: 9.9 }],
    });
  });

  it("finalizes without an amount handed over: no change, no given sent", async () => {
    const user = userEvent.setup();
    const fetchMock = servePos();
    const { onSold } = renderStep();

    expect(finalize().hasAttribute("disabled")).toBe(false);
    expect(text()).not.toContain("Rückgeld");
    await user.click(finalize());

    await waitFor(() => expect(onSold).toHaveBeenCalledTimes(1));
    expect(saleRequests(fetchMock)[0]!.given).toBeNull();
  });

  it("on success shows the status text and empties the basket", async () => {
    const user = userEvent.setup();
    servePos();
    const { onSold } = renderStep();

    await user.click(screen.getByRole("button", { name: "Passend" }));
    await user.click(finalize());

    await waitFor(() =>
      expect(onSold).toHaveBeenCalledWith(`Verkauf 2 über ${eur(9.9)} abgeschlossen.`),
    );
    expect(basketCount()).toBe("0");
  });

  it.each([
    ["insufficientCash", { available: 5 }, `In der Kassa sind nur ${eur(5)}.`],
    ["dayClosed", {}, "Der Kassentag ist abgeschlossen."],
    ["registerInactive", {}, "Die Kassa ist deaktiviert."],
  ])("shows the refusal %s in a dialog and keeps the basket", async (code, extra, message) => {
    const user = userEvent.setup();
    servePos({ sale: () => json(409, { code, ...extra }) });
    const { onSold } = renderStep();

    await user.click(screen.getByRole("button", { name: "Passend" }));
    await user.click(finalize());

    const dialog = await screen.findByRole("alertdialog", { name: "Verkauf nicht möglich" });
    // textContent: getByText normalizes the no-break space of the amount, the message text keeps it.
    expect(dialog.textContent).toContain(message);
    expect(basketCount()).toBe("1");
    expect(onSold).not.toHaveBeenCalled();
  });

  it("Zurück goes back and keeps the basket, sending nothing", async () => {
    const user = userEvent.setup();
    const fetchMock = servePos();
    const { onBack } = renderStep();

    await user.click(screen.getByRole("button", { name: "Zurück" }));
    expect(onBack).toHaveBeenCalledTimes(1);
    expect(basketCount()).toBe("1");
    expect(saleRequests(fetchMock)).toEqual([]);
  });
});

describe("receipt print (feature 012)", () => {
  const PRINT_ID = "0195f6a0-0000-7000-8000-0000000000bb";

  it("hands the transaction and the automatic print to onSold and starts no print itself", async () => {
    const user = userEvent.setup();
    const fetchMock = servePos({
      sale: (body) =>
        json(201, { ...saleAnswer(body), receiptPrint: { id: PRINT_ID, outcome: "queued" } }),
    });
    const { onSold } = renderStep();

    await user.click(finalize());

    await waitFor(() => expect(onSold).toHaveBeenCalledTimes(1));
    const [message, change, receipt] = onSold.mock.calls[0]!;
    expect(message).toBe(`Verkauf 2 über ${eur(9.9)} abgeschlossen.`);
    expect(change).toBeUndefined();
    expect(receipt).toEqual({ transactionId: saleRequests(fetchMock)[0]!.id, printId: PRINT_ID });
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes("receipt-prints"))).toBe(
      false,
    );
    expect(basketCount()).toBe("0");
  });

  it("keeps the change next to the receipt", async () => {
    const user = userEvent.setup();
    servePos({
      sale: (body) =>
        json(201, { ...saleAnswer(body), receiptPrint: { id: PRINT_ID, outcome: "queued" } }),
    });
    const { onSold } = renderStep();

    await user.click(screen.getByRole("button", { name: "50 €" }));
    await user.click(finalize());

    await waitFor(() => expect(onSold).toHaveBeenCalledTimes(1));
    expect(onSold.mock.calls[0]![1]).toBeCloseTo(40.1 * 100, 0);
  });

  it("warns above 'Verkauf abschließen' when the Bondrucker is not ready, both stay enabled (FR-022a)", () => {
    renderStep(basket(), false);

    const warning = screen.getByText(
      "Bondrucker nicht bereit – der Beleg kann nicht gedruckt werden.",
    );
    expect(warning.closest("p")?.querySelector("svg")).not.toBeNull();
    expect(
      warning.compareDocumentPosition(finalize()) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect(finalize().hasAttribute("disabled")).toBe(false);
  });

  it("shows no warning while the printer is ready", () => {
    renderStep(basket(), true);
    expect(text()).not.toContain("Bondrucker nicht bereit");
  });
});

describe("accessibility", () => {
  it("has no axe violations with the printer warning", async () => {
    renderStep(basket(), false);
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations", async () => {
    renderStep();
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("touch targets", () => {
  it("marks the quick selects, Zurück and Verkauf abschließen as primary (56 px, FR-045)", () => {
    renderStep();
    for (const name of [
      "Passend",
      "10 €",
      "20 €",
      "50 €",
      "100 €",
      "Zurück",
      "Verkauf abschließen",
    ]) {
      expect(screen.getByRole("button", { name }).getAttribute("data-touch"), name).toBe("primary");
    }
  });
});
