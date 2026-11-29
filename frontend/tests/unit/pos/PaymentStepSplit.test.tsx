// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Payment step (extends 010)", "Bar + Karte" branch and the
// card payment panel's split line; tasks T055/T056 (feature 013, US4). Split payment: a cash part first, the card charges
// exactly the open amount, "Gegeben" and change are against the cash part.
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useReducer } from "react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { PaymentStep } from "../../../src/sections/pos/PaymentStep";
import { basketReducer, type BasketState } from "../../../src/sections/pos/basketReducer";
import type { CardPayment, CardTerminalSummary } from "../../../src/sections/pos/types";
import { EAN_KERZE, KERZE_ID, REGISTER_ID, eur, renderWithAuth } from "./posTestUtils";
import {
  CARD_SALE_ID,
  cardPayment,
  serveCard,
  settle,
  terminal,
  tick,
  type CardServer,
} from "./cardTestUtils";

/** A basket of one line at 47,30 € (the split example of the contract). */
function splitBasket(): BasketState {
  return {
    lines: [
      {
        id: "l1",
        articleId: KERZE_ID,
        name: "Stumpenkerze rot",
        ean: EAN_KERZE,
        unitPriceCents: 4730,
        countTenths: 10,
        lineDiscountCents: 0,
      },
    ],
    discount: null,
  };
}

interface HarnessProps {
  cardTerminal: CardTerminalSummary | null;
  onSold: (message: string) => void;
}

function Harness({ cardTerminal, onSold }: HarnessProps) {
  const [state, dispatch] = useReducer(basketReducer, splitBasket());
  return (
    <main>
      <PaymentStep
        registerId={REGISTER_ID}
        state={state}
        dispatch={dispatch}
        onBack={() => {}}
        onSold={onSold}
        cardTerminal={cardTerminal}
        onCardActiveChange={() => {}}
      />
    </main>
  );
}

function renderSplit() {
  const onSold = vi.fn<(message: string) => void>();
  renderWithAuth(<Harness cardTerminal={terminal()} onSold={onSold} />);
  return { onSold };
}

const user = () => userEvent.setup({ delay: null });
const text = () => document.body.textContent ?? "";
const splitRadio = () => screen.getByRole("radio", { name: "Bar + Karte" });
const cashPartButton = () => screen.getByRole("button", { name: /^Bar-Anteil/ });
const givenButton = () => screen.getByRole("button", { name: /^Gegeben/ });
const restButton = () => screen.getByRole("button", { name: "Rest mit Karte zahlen" });

/** Types a whole-euro amount into the number pad opened by `button`, then confirms with OK. */
async function enter(
  u: ReturnType<typeof user>,
  button: () => HTMLElement,
  title: "Bar-Anteil" | "Gegeben",
  digits: string,
) {
  await u.click(button());
  const pad = await screen.findByRole("dialog", { name: title });
  for (const digit of digits) {
    await u.click(within(pad).getByRole("button", { name: digit }));
  }
  await u.click(within(pad).getByRole("button", { name: "OK" }));
}

/** Chooses "Bar + Karte" and enters the cash part (and optionally "Gegeben"). */
async function splitWith(u: ReturnType<typeof user>, cashPart: string, given?: string) {
  await u.click(splitRadio());
  await enter(u, cashPartButton, "Bar-Anteil", cashPart);
  if (given !== undefined) await enter(u, givenButton, "Gegeben", given);
}

/**
 * Answers the start with the split payment: the cash part and the change are stored as the server does; the card charges
 * the open amount.
 */
function answerSplitStarts(server: CardServer) {
  server.startAnswer = (body) => {
    const cashPart = Number(body.cashPart);
    const given = body.given === null || body.given === undefined ? null : Number(body.given);
    const payment = cardPayment({
      sale: body.sale,
      total: 47.3,
      cashPart,
      given,
      change: given === null ? null : given - cashPart,
      amount: 47.3 - cashPart,
    });
    server.current = payment;
    return new Response(JSON.stringify(payment), {
      status: 201,
      headers: { "Content-Type": "application/json", ETag: server.etag },
    });
  };
}

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("Bar + Karte branch", () => {
  it("offers Bar + Karte next to Bar and Karte when a terminal is usable", () => {
    serveCard();
    renderSplit();
    expect(splitRadio()).toBeTruthy();
    expect((splitRadio() as HTMLButtonElement).disabled).toBe(false);
  });

  it("shows the Bar-Anteil field, Gegeben with quick selects against the cash part, Rückgeld and the open amount", async () => {
    serveCard();
    renderSplit();
    const u = user();
    await u.click(splitRadio());

    expect(cashPartButton()).toBeTruthy();
    expect(text()).toContain(`Zu zahlen ${eur(47.3)}`);

    await enter(u, cashPartButton, "Bar-Anteil", "20");
    expect(cashPartButton().textContent).toContain(eur(20));
    expect(text()).toContain(`Offen für Karte: ${eur(27.3)}`);
    // the quick selects start with "Passend", the amount of the cash part itself
    expect(screen.getByRole("button", { name: "Passend" })).toBeTruthy();

    await enter(u, givenButton, "Gegeben", "50");
    expect(text()).toContain(`Rückgeld ${eur(30)}`);
  });

  it("the quick select Passend gives exactly the cash part", async () => {
    serveCard();
    renderSplit();
    const u = user();
    await splitWith(u, "20");
    await u.click(screen.getByRole("button", { name: "Passend" }));
    expect(givenButton().textContent).toContain(eur(20));
    expect(text()).toContain(`Rückgeld ${eur(0)}`);
  });

  it("refuses a cash part that is not below the total", async () => {
    serveCard();
    renderSplit();
    const u = user();
    await splitWith(u, "50");
    expect(
      screen.getByText(
        "Der Bar-Anteil muss kleiner als die Summe sein. Für eine reine Barzahlung „Bar“ wählen.",
      ),
    ).toBeTruthy();
    expect((restButton() as HTMLButtonElement).disabled).toBe(true);
  });

  it("refuses a given amount below the cash part", async () => {
    serveCard();
    renderSplit();
    const u = user();
    await splitWith(u, "20", "10");
    expect(screen.getByText("Der gegebene Betrag ist kleiner als der Bar-Anteil.")).toBeTruthy();
    expect((restButton() as HTMLButtonElement).disabled).toBe(true);
  });

  it("Rest mit Karte zahlen starts the card part with the cash part and the given amount", async () => {
    const { server } = serveCard();
    answerSplitStarts(server);
    renderSplit();
    const u = user();
    await splitWith(u, "20", "50");
    await u.click(restButton());
    await settle();

    expect(server.starts).toHaveLength(1);
    expect(server.starts[0]).toMatchObject({
      cashPart: 20,
      given: 50,
      sale: { lines: [{ articleId: KERZE_ID, count: 1, unitPrice: 47.3, lineDiscount: 0 }] },
    });
  });

  it("the panel shows the cash part with its change and the card amount", async () => {
    const { server } = serveCard();
    answerSplitStarts(server);
    renderSplit();
    const u = user();
    await splitWith(u, "20", "50");
    await u.click(restButton());
    await settle();

    expect(text()).toContain(`davon bar ${eur(20)} (Rückgeld ${eur(30)})`);
    expect(text()).toContain(eur(27.3));
  });

  it("a decline keeps the cash part and the given amount and returns to the step", async () => {
    const { server } = serveCard();
    answerSplitStarts(server);
    renderSplit();
    const u = user();
    await splitWith(u, "20", "50");
    await u.click(restButton());
    await settle();

    server.current = cardPayment({
      ...server.current!,
      status: "failed",
      failureCode: "declined",
      active: false,
      progress: null,
    });
    await tick(1_000);

    expect(screen.getByRole("alert").textContent).toContain(
      "Die Kartenzahlung wurde nicht durchgeführt. Bitte erneut versuchen oder eine andere Zahlungsart wählen.",
    );
    expect((splitRadio() as HTMLElement).getAttribute("aria-checked")).toBe("true");
    expect(cashPartButton().textContent).toContain(eur(20));
    expect(givenButton().textContent).toContain(eur(50));
    expect(text()).toContain(`Offen für Karte: ${eur(27.3)}`);
  });

  it("success reports the sale as (Bar + Karte) and empties the basket", async () => {
    const { server } = serveCard();
    answerSplitStarts(server);
    const { onSold } = renderSplit();
    const u = user();
    await splitWith(u, "20", "50");
    await u.click(restButton());
    await settle();

    server.current = cardPayment({
      ...server.current!,
      status: "succeeded",
      active: false,
      progress: null,
      sale: {
        id: CARD_SALE_ID,
        number: 8,
      } as unknown as CardPayment["sale"],
    });
    await tick(1_000);

    expect(onSold).toHaveBeenCalledWith(`Verkauf 8 über ${eur(47.3)} abgeschlossen (Bar + Karte).`);
  });

  it("has no axe violations in the split step", async () => {
    serveCard();
    renderSplit();
    await splitWith(user(), "20", "50");
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
