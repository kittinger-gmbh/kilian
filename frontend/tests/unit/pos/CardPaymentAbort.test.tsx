// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Card payment panel" and "Outcomes", research R9 (ETag and
// If-Match), R10 (timeout, unclear, resolve). Feature 013, US2 (tasks.md T050).
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useReducer } from "react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { CardPaymentPanel } from "../../../src/sections/pos/CardPaymentPanel";
import { PaymentStep } from "../../../src/sections/pos/PaymentStep";
import { basketReducer, type BasketState } from "../../../src/sections/pos/basketReducer";
import {
  EAN_KERZE,
  KERZE_ID,
  REGISTER_ID,
  cashier,
  json,
  manager,
  renderWithAuth,
} from "./posTestUtils";
import {
  cardPayment,
  paymentPolls,
  serveCard,
  settle,
  terminal,
  tick,
  type CardTerminalSummary,
} from "./cardTestUtils";

type PanelProps = Parameters<typeof CardPaymentPanel>[0];

const ABORT_LABEL = "Zahlung abbrechen";
const ABORTING_LABEL = "Abbruch wird angefordert …";
const RESOLVE_LABEL = "Als fehlgeschlagen markieren";
const ABORT_NOT_POSSIBLE =
  "Die Zahlung wird bereits verarbeitet und kann nicht mehr abgebrochen werden. Bitte das Ergebnis abwarten.";
const UNCLEAR =
  "Das Ergebnis der Kartenzahlung ist noch unklar. Bitte die Anzeige am Terminal prüfen.";
const RESOLVE_CONFIRM =
  "Nur wählen, wenn die Zahlung im SumUp-Konto nicht als erfolgreich aufscheint.";

/** A user who may resolve unclear card payments: an Admin with the card terminal permission. */
const resolver = {
  ...manager,
  permissions: [...manager.permissions, "cardTerminals.manage"] as typeof manager.permissions,
};

const base: PanelProps = {
  status: "running",
  progress: "waitingForCard",
  amountCents: 990,
  terminalName: "Terminal Laden",
};

const abortButton = () => screen.queryByRole("button", { name: ABORT_LABEL });
const text = () => document.body.textContent ?? "";

describe("card payment panel: abort and resolve", () => {
  it.each<[string, Partial<PanelProps>]>([
    ["starting", { status: "starting", progress: null }],
    ["running", {}],
  ])("shows 'Zahlung abbrechen' with an abort handler in state %s", (_name, over) => {
    const onAbort = vi.fn();
    render(<CardPaymentPanel {...base} {...over} onAbort={onAbort} />);
    const button = screen.getByRole("button", { name: ABORT_LABEL });
    expect((button as HTMLButtonElement).disabled).toBe(false);
    expect(button.getAttribute("data-touch")).toBe("primary");
  });

  it("calls the handler when the abort is tapped", async () => {
    const onAbort = vi.fn();
    render(<CardPaymentPanel {...base} onAbort={onAbort} />);
    await userEvent.setup().click(screen.getByRole("button", { name: ABORT_LABEL }));
    expect(onAbort).toHaveBeenCalledTimes(1);
  });

  it("shows no abort button without a handler", () => {
    render(<CardPaymentPanel {...base} />);
    expect(abortButton()).toBeNull();
  });

  it.each<[string, Partial<PanelProps>]>([
    ["timingOut", { status: "timingOut", progress: null }],
    ["unclear", { status: "unclear", progress: null }],
  ])("shows no abort button in state %s", (_name, over) => {
    render(<CardPaymentPanel {...base} {...over} onAbort={vi.fn()} />);
    expect(abortButton()).toBeNull();
  });

  it("disables the button and says the abort is requested once tapped", () => {
    render(<CardPaymentPanel {...base} onAbort={vi.fn()} abortRequested />);
    const button = screen.getByRole("button", { name: ABORTING_LABEL });
    expect((button as HTMLButtonElement).disabled).toBe(true);
    expect(abortButton()).toBeNull();
  });

  it("shows the timing-out text without a button", () => {
    render(<CardPaymentPanel {...base} status="timingOut" progress={null} onAbort={vi.fn()} />);
    expect(liveText()).toContain("Die Zahlung dauert zu lange und wird abgebrochen …");
  });

  it("offers the resolve button only for an unclear payment with a handler", () => {
    const { unmount } = render(
      <CardPaymentPanel {...base} status="unclear" progress={null} onResolve={vi.fn()} />,
    );
    expect(screen.getByRole("button", { name: RESOLVE_LABEL })).toBeTruthy();
    unmount();

    render(<CardPaymentPanel {...base} status="unclear" progress={null} />);
    expect(screen.queryByRole("button", { name: RESOLVE_LABEL })).toBeNull();
  });

  it("never offers the resolve button while the payment runs", () => {
    render(<CardPaymentPanel {...base} onResolve={vi.fn()} />);
    expect(screen.queryByRole("button", { name: RESOLVE_LABEL })).toBeNull();
  });

  it("has no axe violations with the abort and the resolve button", async () => {
    render(
      <main>
        <CardPaymentPanel {...base} onAbort={vi.fn()} />
        <CardPaymentPanel {...base} status="unclear" progress={null} onResolve={vi.fn()} />
      </main>,
    );
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

function liveText(): string {
  return document.querySelector('[aria-live="polite"]')?.textContent ?? "";
}

// The sales page's payment step with the card payment, as in PaymentStepCard.test.tsx.
function basket(): BasketState {
  return {
    lines: [
      {
        id: "l1",
        articleId: KERZE_ID,
        name: "Stumpenkerze rot",
        ean: EAN_KERZE,
        unitPriceCents: 990,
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
  onCardActiveChange: (active: boolean) => void;
}

function Harness({ cardTerminal, onSold, onCardActiveChange }: HarnessProps) {
  const [state, dispatch] = useReducer(basketReducer, basket());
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
        onCardActiveChange={onCardActiveChange}
      />
    </main>
  );
}

function renderStep(signedIn: typeof cashier = cashier) {
  const onSold = vi.fn<(message: string) => void>();
  const onCardActiveChange = vi.fn<(active: boolean) => void>();
  renderWithAuth(
    <Harness cardTerminal={terminal()} onSold={onSold} onCardActiveChange={onCardActiveChange} />,
    signedIn,
  );
  return { onSold, onCardActiveChange };
}

const user = () => userEvent.setup({ delay: null });

/** Chooses Karte and starts the card payment; the first poll has happened when the abort is tapped. */
async function startPayment(u: ReturnType<typeof user>) {
  await u.click(screen.getByRole("radio", { name: "Karte" }));
  await u.click(screen.getByRole("button", { name: "Kartenzahlung starten" }));
  await settle();
}

const tapAbort = async (u: ReturnType<typeof user>) => {
  await u.click(screen.getByRole("button", { name: ABORT_LABEL }));
  await settle();
};

beforeEach(() => {
  vi.useFakeTimers({ shouldAdvanceTime: true });
});
afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("aborting a card payment", () => {
  it("sends DELETE with the ETag of the last answer and shows the requested abort", async () => {
    const { server, fetchMock } = serveCard();
    const u = user();
    renderStep();
    await startPayment(u);
    await tick(1_000);

    await tapAbort(u);
    expect(server.aborts).toEqual([server.etag]);
    expect(screen.getByRole("button", { name: ABORTING_LABEL }).hasAttribute("disabled")).toBe(
      true,
    );
    const deletes = fetchMock.mock.calls.filter(([, init]) => init?.method === "DELETE");
    expect(deletes).toHaveLength(1);
  });

  it("a stale ETag (412) is no error: the button is back and the panel keeps following", async () => {
    const { server, fetchMock } = serveCard();
    const u = user();
    renderStep();
    await startPayment(u);
    await tick(1_000);

    server.etag = '"p2"'; // the status changed since the last poll
    await tapAbort(u);
    expect(server.aborts).toEqual(['"p1"']);
    expect(screen.queryByRole("alert")).toBeNull();
    expect(screen.getByRole("button", { name: ABORT_LABEL })).toBeTruthy();

    const polls = paymentPolls(fetchMock);
    await tick(1_000);
    expect(paymentPolls(fetchMock)).toBeGreaterThan(polls);
  });

  it("abortNotPossible shows the message and the panel keeps following", async () => {
    const { server, fetchMock } = serveCard();
    server.abortAnswer = () => json(409, { code: "abortNotPossible" });
    const u = user();
    renderStep();
    await startPayment(u);
    await tick(1_000);

    await tapAbort(u);
    const alert = screen.getByRole("alert");
    expect(alert.textContent).toContain(ABORT_NOT_POSSIBLE);
    expect(screen.getByText("Bitte Karte an das Terminal halten oder einstecken.")).toBeTruthy();
    expect(screen.getByRole("button", { name: ABORT_LABEL })).toBeTruthy();

    server.current = cardPayment({ progress: "processing" });
    const polls = paymentPolls(fetchMock);
    await tick(1_000);
    expect(paymentPolls(fetchMock)).toBeGreaterThan(polls);
    expect(screen.getByText("Zahlung wird verarbeitet …")).toBeTruthy();
  });

  it("aborted: the info banner, back to the step with the basket, and a new start at once", async () => {
    const { server } = serveCard();
    const u = user();
    const { onCardActiveChange, onSold } = renderStep();
    await startPayment(u);
    await tick(1_000);
    await tapAbort(u);

    server.current = cardPayment({
      status: "aborted",
      failureCode: "aborted",
      active: false,
      progress: null,
    });
    await tick(1_000);

    const banner = screen.getByRole("status");
    expect(banner.textContent).toContain("Die Kartenzahlung wurde abgebrochen.");
    expect(document.activeElement).toBe(banner);
    expect(screen.getByTestId("basket-count").textContent).toBe("1");
    expect(onSold).not.toHaveBeenCalled();
    expect(onCardActiveChange).toHaveBeenLastCalledWith(false);

    // the start is possible at once, with the same sale id
    await u.click(screen.getByRole("radio", { name: "Karte" }));
    await u.click(screen.getByRole("button", { name: "Kartenzahlung starten" }));
    await settle();
    expect(server.starts).toHaveLength(2);
    expect(server.starts[1]!.sale.id).toBe(server.starts[0]!.sale.id);
  });
});

describe("timeout and unclear outcomes", () => {
  it.each([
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
    "%s: a banner on the step with the basket kept",
    async (_name, over, role, message) => {
      const { server } = serveCard();
      const u = user();
      const { onSold } = renderStep();
      await startPayment(u);

      server.current = cardPayment({ ...over, active: false, progress: null });
      await tick(1_000);
      expect(screen.getByRole(role).textContent).toContain(message);
      expect(screen.getByTestId("basket-count").textContent).toBe("1");
      expect(onSold).not.toHaveBeenCalled();
    },
  );

  it("timingOut shows the text and no abort button", async () => {
    const { server } = serveCard();
    const u = user();
    renderStep();
    await startPayment(u);

    server.current = cardPayment({ status: "timingOut", progress: null });
    await tick(1_000);
    expect(text()).toContain("Die Zahlung dauert zu lange und wird abgebrochen …");
    expect(abortButton()).toBeNull();
  });

  it("unclear shows the warning and keeps asking SumUp; a cashier gets no resolve button", async () => {
    const { server } = serveCard();
    const u = user();
    renderStep();
    await startPayment(u);

    server.current = cardPayment({ status: "unclear", progress: null, resolvable: true });
    await tick(1_000);
    expect(text()).toContain(UNCLEAR);
    expect(text()).toContain("Es wird weiter bei SumUp nachgefragt.");
    expect(abortButton()).toBeNull();
    expect(screen.queryByRole("button", { name: RESOLVE_LABEL })).toBeNull();
  });

  it("an Admin sees the resolve button once resolvable and confirms it with If-Match", async () => {
    const { server } = serveCard();
    const u = user();
    const { onSold } = renderStep(resolver);
    await startPayment(u);

    server.current = cardPayment({ status: "unclear", progress: null, resolvable: true });
    await tick(1_000);
    await u.click(screen.getByRole("button", { name: RESOLVE_LABEL }));

    const dialog = screen.getByRole("alertdialog");
    expect(within(dialog).getByText(RESOLVE_CONFIRM)).toBeTruthy();
    await u.click(within(dialog).getByRole("button", { name: RESOLVE_LABEL }));
    await settle();

    expect(server.resolves).toEqual([server.etag]);
    expect(text()).toContain("Die Kartenzahlung wurde als fehlgeschlagen markiert.");
    expect(onSold).not.toHaveBeenCalled();
  });

  it("an Admin gets no resolve button before the payment is resolvable", async () => {
    const { server } = serveCard();
    const u = user();
    renderStep(resolver);
    await startPayment(u);

    server.current = cardPayment({ status: "unclear", progress: null, resolvable: false });
    await tick(1_000);
    expect(text()).toContain(UNCLEAR);
    expect(screen.queryByRole("button", { name: RESOLVE_LABEL })).toBeNull();
    expect(server.resolves).toEqual([]);
  });

  it("has no axe violations while the payment is unclear and the Admin can resolve it", async () => {
    const { server } = serveCard();
    const u = user();
    renderStep(resolver);
    await startPayment(u);
    server.current = cardPayment({ status: "unclear", progress: null, resolvable: true });
    await tick(1_000);
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("has no axe violations while the abort is offered", async () => {
    serveCard();
    const u = user();
    renderStep();
    await startPayment(u);
    expect(abortButton()).not.toBeNull();
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
