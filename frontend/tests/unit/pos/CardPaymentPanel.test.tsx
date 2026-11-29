// Contract: specs/013-card-payments-sumup/contracts/ui-routes.md "Card payment panel", design-guidelines 3r, "Accessibility".
import { render, screen } from "@testing-library/react";
import { axe } from "vitest-axe";
import { describe, expect, it } from "vitest";
import { CardPaymentPanel } from "../../../src/sections/pos/CardPaymentPanel";
import { eur } from "./posTestUtils";
import { TERMINAL_NAME } from "./cardTestUtils";

type Props = Parameters<typeof CardPaymentPanel>[0];

const base: Props = {
  status: "running",
  progress: "waitingForCard",
  amountCents: 4700,
  terminalName: TERMINAL_NAME,
};

const liveRegion = () => document.querySelector('[aria-live="polite"]');

describe("card payment panel", () => {
  it.each<[string, Partial<Props>, string]>([
    ["starting", { status: "starting", progress: null }, "Betrag wird an das Terminal gesendet …"],
    ["waitingForCard", {}, "Bitte Karte an das Terminal halten oder einstecken."],
    ["waitingForPin", { progress: "waitingForPin" }, "Bitte PIN am Terminal eingeben."],
    [
      "waitingForSignature",
      { progress: "waitingForSignature" },
      "Bitte am Terminal unterschreiben.",
    ],
    ["processing", { progress: "processing" }, "Zahlung wird verarbeitet …"],
    ["no sub-state", { progress: null }, "Zahlung wird verarbeitet …"],
    [
      "timingOut",
      { status: "timingOut", progress: null },
      "Die Zahlung dauert zu lange und wird abgebrochen …",
    ],
  ])("shows the progress text of %s in the polite live region", (_name, over, text) => {
    render(<CardPaymentPanel {...base} {...over} />);
    const region = liveRegion();
    expect(region).not.toBeNull();
    expect(region!.textContent).toContain(text);
  });

  it("takes the focus when it opens, so the start button that disappears does not drop it to the page", () => {
    render(<CardPaymentPanel {...base} status="starting" progress={null} />);
    const panel = screen.getByRole("group", { name: "Kartenzahlung" });
    expect(document.activeElement).toBe(panel);
  });

  it("shows the amount, the terminal and a spinner that carries no meaning alone", () => {
    render(<CardPaymentPanel {...base} />);
    expect(document.body.textContent).toContain(eur(47));
    expect(document.body.textContent).toContain(`Terminal: ${TERMINAL_NAME}`);
    expect(
      document.querySelector('[data-testid="card-spinner"]')?.getAttribute("aria-hidden"),
    ).toBe("true");
  });

  it("names the cash part and the change of a split payment", () => {
    render(<CardPaymentPanel {...base} cashPartCents={2000} changeCents={300} />);
    expect(document.body.textContent).toContain(`davon bar ${eur(20)} (Rückgeld ${eur(3)})`);
  });

  it("shows no cash line without a cash part", () => {
    render(<CardPaymentPanel {...base} />);
    expect(document.body.textContent).not.toContain("davon bar");
  });

  it("explains an unclear result as a warning and keeps asking SumUp", () => {
    render(<CardPaymentPanel {...base} status="unclear" progress={null} />);
    const text = liveRegion()!.textContent ?? "";
    expect(text).toContain(
      "Das Ergebnis der Kartenzahlung ist noch unklar. Bitte die Anzeige am Terminal prüfen.",
    );
    expect(text).toContain("Es wird weiter bei SumUp nachgefragt.");
    expect(screen.queryByRole("button", { name: "Zahlung abbrechen" })).toBeNull();
  });

  it("offers no abort button without an abort handler (US2 adds it)", () => {
    render(<CardPaymentPanel {...base} />);
    expect(screen.queryByRole("button")).toBeNull();
  });

  it.each<[string, Partial<Props>]>([
    ["starting", { status: "starting", progress: null }],
    ["running", {}],
    ["split", { cashPartCents: 2000, changeCents: 300 }],
    ["timingOut", { status: "timingOut", progress: null }],
    ["unclear", { status: "unclear", progress: null }],
  ])("has no axe violations in state %s", async (_name, over) => {
    render(
      <main>
        <CardPaymentPanel {...base} {...over} />
      </main>,
    );
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
