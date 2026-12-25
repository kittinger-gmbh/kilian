// Feature 012 (T098): the register history shows a checked yearly receipt as "Jahresbeleg geprüft: {Stempel}". The backend writes
// the stamp as text ("dd.MM.yyyy HH:mm (Name)") under the key `yearlyReceiptChecked`.
import { describe, expect, it } from "vitest";
import { registerHistoryFormat } from "../../../../src/sections/admin/registers/registerHistory";

describe("register history: yearly receipt check", () => {
  it("labels the key yearlyReceiptChecked as Jahresbeleg geprüft", () => {
    expect(registerHistoryFormat.fieldLabels.yearlyReceiptChecked).toBe("Jahresbeleg geprüft");
  });

  it("shows the stamp text as it was written", () => {
    expect(
      registerHistoryFormat.formatValue?.(
        "yearlyReceiptChecked",
        "14.02.2027 09:30 (Erika Muster)",
      ),
    ).toBe("14.02.2027 09:30 (Erika Muster)");
  });
});
