import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { PrinterField, usePrinterChoice } from "../../../src/sections/printers/PrinterField";
import type { Printer } from "../../../src/sections/printers/types";
import { json } from "../detailsTestUtils";
import { AuthWrapper } from "../labels/labelTestUtils";

// Contract (specs/011-printer-selection/contracts/ui-routes.md, "Print dialogs (changed)"): the field "Drucker" lists all
// label printers, "{name} – {status}" when not ready, unavailable ones as disabled options; pre-selected: the default
// printer when available, else none ("Drucker wählen"); polled every 15 s; a choice of the User is never changed by a poll.

const printer = (over: Partial<Printer>): Printer => ({
  id: "p0",
  name: "Kasse",
  model: "LW450",
  type: "label",
  isDefault: false,
  status: "ready",
  statusMessage: null,
  statusReportedAt: null,
  available: true,
  certificateNotAfter: null,
  ...over,
});
const KASSE = printer({ id: "p1", name: "Kasse", isDefault: true });
const LAGER = printer({ id: "p2", name: "Lager", status: "ready" });
const KELLER = printer({
  id: "p3",
  name: "Keller",
  status: "noLabels",
  available: false,
});

const fetchMock = vi.fn();
let printers: Printer[] = [];

function Host() {
  const choice = usePrinterChoice();
  return (
    <>
      <PrinterField choice={choice} />
      <output data-testid="selected">{choice.selected?.id ?? "none"}</output>
    </>
  );
}

const settle = () => act(async () => vi.advanceTimersByTimeAsync(0));
const tick = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
const combobox = () => screen.getByRole("combobox", { name: /Drucker/ });
const selected = () => screen.getByTestId("selected").textContent;

describe("PrinterField", () => {
  beforeEach(() => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation(async () => json(200, printers));
    printers = [KELLER, KASSE, LAGER];
  });
  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    fetchMock.mockReset();
  });

  it("pre-selects the default printer when it is available", async () => {
    render(<Host />, { wrapper: AuthWrapper });
    await settle();
    expect(selected()).toBe("p1");
    expect(combobox().textContent).toContain("Kasse");
  });

  it("pre-selects nothing when the default is unavailable and shows 'Drucker wählen'", async () => {
    printers = [printer({ ...KASSE, status: "notConnected", available: false }), LAGER];
    render(<Host />, { wrapper: AuthWrapper });
    await settle();
    expect(selected()).toBe("none");
    expect(combobox().textContent).toContain("Drucker wählen");
  });

  it("lists the label printers with the status when not ready; unavailable ones are disabled", async () => {
    render(<Host />, { wrapper: AuthWrapper });
    await settle();
    const user = userEvent.setup({ delay: null });
    await user.click(combobox());
    const options = screen.getAllByRole("option");
    expect(options.map((option) => option.textContent)).toEqual([
      "Keller – Keine Etiketten",
      "Kasse",
      "Lager",
    ]);
    expect(options[0]?.getAttribute("aria-disabled")).toBe("true");
    expect(options[1]?.hasAttribute("aria-disabled")).toBe(false);
  });

  it("leaves out printers that are not label printers", async () => {
    printers = [KASSE, { ...LAGER, type: "receipt" } as unknown as Printer];
    render(<Host />, { wrapper: AuthWrapper });
    await settle();
    const user = userEvent.setup({ delay: null });
    await user.click(combobox());
    expect(screen.getAllByRole("option").map((option) => option.textContent)).toEqual(["Kasse"]);
  });

  it("keeps the choice of the User when a poll brings a different default or a status change", async () => {
    render(<Host />, { wrapper: AuthWrapper });
    await settle();
    const user = userEvent.setup({ delay: null });
    await user.click(combobox());
    await user.click(screen.getByRole("option", { name: "Lager" }));
    expect(selected()).toBe("p2");

    printers = [KELLER, { ...KASSE, isDefault: false }, { ...LAGER, isDefault: true }];
    await tick(15_000);
    expect(selected()).toBe("p2");
    printers = [KELLER, KASSE, { ...LAGER, status: "paused", available: false }];
    await tick(15_000);
    expect(selected()).toBe("p2");
    expect(combobox().textContent).toContain("Lager – Pausiert");
  });

  it("polls every 15 seconds while mounted", async () => {
    const view = render(<Host />, { wrapper: AuthWrapper });
    await settle();
    await tick(15_000);
    await tick(15_000);
    const count = () => fetchMock.mock.calls.filter(([url]) => url === "/api/printers").length;
    expect(count()).toBe(3);
    view.unmount();
    await tick(30_000);
    expect(count()).toBe(3);
  });

  it("pre-selects the default when it becomes available later, if the User has not chosen", async () => {
    printers = [{ ...KASSE, status: "notConnected", available: false }, LAGER];
    render(<Host />, { wrapper: AuthWrapper });
    await settle();
    expect(selected()).toBe("none");
    printers = [KASSE, LAGER];
    await tick(15_000);
    expect(selected()).toBe("p1");
  });

  it("shows the error text at the field", async () => {
    function WithError() {
      const choice = usePrinterChoice();
      return <PrinterField choice={choice} error="Bitte einen Drucker wählen." />;
    }
    render(<WithError />, { wrapper: AuthWrapper });
    await settle();
    expect(screen.getByText("Bitte einen Drucker wählen.")).toBeTruthy();
    expect(combobox().getAttribute("aria-invalid")).toBe("true");
  });

  it("has no accessibility violations", async () => {
    vi.useRealTimers();
    const { container } = render(<Host />, { wrapper: AuthWrapper });
    await screen.findByText("Kasse", { selector: "[role=combobox] *, [role=combobox]" });
    expect((await axe(container)).violations).toEqual([]);
  });
});
