import { describe, expect, it } from "vitest";
import {
  labelFailureText,
  labelNetworkErrorText,
  labelReasonText,
  labelSuccessText,
  labelUnknownText,
} from "../../../src/sections/labels/labelTexts";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Quantity dialog"): failure texts are the
// prefix "Die Etiketten konnten nicht gedruckt werden: " followed by the reason text; the unknown outcome
// and the network / 5xx error have their own texts; the success text has a singular form.

describe("labelReasonText", () => {
  it.each([
    [
      "printerOffline",
      "Der Etikettendrucker ist nicht erreichbar. Bitte prüfen Sie, ob der Druckdienst im Geschäft läuft.",
    ],
    [
      "notReached",
      "Der Druckauftrag hat den Drucker nicht erreicht. Bitte versuchen Sie es erneut.",
    ],
    ["printerPaused", "Der Drucker ist angehalten."],
    ["paperOut", "Im Drucker sind keine Etiketten eingelegt."],
    ["printerError", "Der Drucker meldet einen Fehler."],
  ])("names the reason %s", (reason, text) => {
    expect(labelReasonText(reason)).toBe(text);
  });
});

describe("labelFailureText", () => {
  it("prefixes the reason text with the failure lead-in", () => {
    expect(labelFailureText("paperOut")).toBe(
      "Die Etiketten konnten nicht gedruckt werden: Im Drucker sind keine Etiketten eingelegt.",
    );
  });
});

describe("labelUnknownText", () => {
  it("tells the user the outcome is unclear and to check the printer first", () => {
    expect(labelUnknownText()).toBe(
      "Unklar, ob die Etiketten gedruckt wurden. Bitte prüfen Sie den Drucker, bevor Sie erneut drucken.",
    );
  });
});

describe("labelNetworkErrorText", () => {
  it("is the text for a network error or a 5xx answer", () => {
    expect(labelNetworkErrorText()).toBe(
      "Die Etiketten konnten nicht gedruckt werden. Bitte versuchen Sie es erneut.",
    );
  });
});

describe("labelSuccessText", () => {
  it("names the count and the article in the plural", () => {
    expect(labelSuccessText(3, "Stumpenkerze rot")).toBe(
      "3 Etiketten für „Stumpenkerze rot“ gedruckt.",
    );
  });

  it("uses the singular for one label", () => {
    expect(labelSuccessText(1, "Stumpenkerze rot")).toBe(
      "1 Etikett für „Stumpenkerze rot“ gedruckt.",
    );
  });
});
