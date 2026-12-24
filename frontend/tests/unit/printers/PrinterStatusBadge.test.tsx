import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { axe } from "vitest-axe";
import {
  DefaultPrinterBadge,
  PrinterStatusBadge,
} from "../../../src/sections/printers/PrinterStatusBadge";
import {
  printerStatusShortText,
  printerStatusText,
  printerStatusTone,
} from "../../../src/sections/printers/printerTexts";
import type { PrinterStatus } from "../../../src/sections/printers/types";

// Contract: specs/011-printer-selection/contracts/ui-routes.md, "Status texts and badges".
// Status is always text; the badge tone only repeats it.

describe("printerStatusText", () => {
  it.each<[PrinterStatus, string]>([
    ["ready", "Bereit"],
    ["paused", "Pausiert"],
    ["noLabels", "Keine Etiketten"],
    ["switchedOff", "Ausgeschaltet"],
    ["notConnected", "Nicht verbunden"],
    ["notSetUp", "Noch nicht eingerichtet"],
  ])("names %s as %s", (status, text) => {
    expect(printerStatusText({ status })).toBe(text);
  });

  it("names the error with its message", () => {
    expect(printerStatusText({ status: "error", statusMessage: "Papierstau im Drucker" })).toBe(
      "Fehler – Papierstau im Drucker",
    );
  });

  it("names noLabels of a Bondrucker Kein Papier instead of Keine Etiketten (feature 012)", () => {
    expect(printerStatusText({ status: "noLabels", type: "receipt" })).toBe("Kein Papier");
    expect(printerStatusText({ status: "noLabels", type: "label" })).toBe("Keine Etiketten");
    expect(printerStatusTone("noLabels")).toBe("warning");
  });

  it("names a bare error when there is no message", () => {
    expect(printerStatusText({ status: "error", statusMessage: null })).toBe("Fehler");
  });
});

describe("printerStatusShortText", () => {
  it.each<[PrinterStatus, string]>([
    ["paused", "pausiert"],
    ["noLabels", "ohne Etiketten"],
    ["error", "meldet einen Fehler"],
    ["switchedOff", "ausgeschaltet"],
    ["notConnected", "nicht verbunden"],
    ["notSetUp", "noch nicht eingerichtet"],
  ])("gives %s the lower-case form %s", (status, text) => {
    expect(printerStatusShortText(status)).toBe(text);
  });
});

describe("printerStatusTone", () => {
  it.each<[PrinterStatus, string]>([
    ["ready", "success"],
    ["paused", "warning"],
    ["noLabels", "warning"],
    ["error", "danger"],
    ["switchedOff", "danger"],
    ["notConnected", "neutral"],
    ["notSetUp", "neutral"],
  ])("gives %s the %s tone", (status, tone) => {
    expect(printerStatusTone(status)).toBe(tone);
  });
});

describe("PrinterStatusBadge", () => {
  it.each<[PrinterStatus, string]>([
    ["ready", "Bereit"],
    ["paused", "Pausiert"],
    ["noLabels", "Keine Etiketten"],
    ["switchedOff", "Ausgeschaltet"],
    ["notConnected", "Nicht verbunden"],
    ["notSetUp", "Noch nicht eingerichtet"],
  ])("shows the text of %s as visible text", (status, text) => {
    render(<PrinterStatusBadge status={status} />);
    expect(screen.getByText(text).textContent).toBe(text);
  });

  it("shows the error text with the message", () => {
    render(<PrinterStatusBadge status="error" statusMessage="Tür offen" />);
    expect(screen.getByText("Fehler – Tür offen").textContent).toBe("Fehler – Tür offen");
  });

  it("has no accessibility violations", async () => {
    const { container } = render(<PrinterStatusBadge status="paused" />);
    const results = await axe(container);
    expect(results.violations).toEqual([]);
  });
});

describe("DefaultPrinterBadge", () => {
  it("shows the default mark as text", () => {
    render(<DefaultPrinterBadge />);
    expect(screen.getByText("Standarddrucker").textContent).toBe("Standarddrucker");
  });
});
