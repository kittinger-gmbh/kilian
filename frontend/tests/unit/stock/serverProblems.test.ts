import { describe, expect, it } from "vitest";
import { t } from "../../../src/i18n/de";
import { problemMessage, problemsFromServer } from "../../../src/sections/stock/movementDocument";

// Contract (ui-routes.md, "Messages"): a server field error on save or finalize is shown at its field.
// `lines[i].quantity` = notPositive belongs to the line at index i; `reasonId` = notAllowed belongs to the reason.

const LINE_A = "0195f6a0-0000-7000-8000-0000000000a1";
const LINE_B = "0195f6a0-0000-7000-8000-0000000000a2";

describe("problemsFromServer", () => {
  it("maps a quantity notPositive to its line by index", () => {
    const problems = problemsFromServer({ "lines[1].quantity": ["notPositive"] }, [LINE_A, LINE_B]);

    expect(problems).toEqual([{ code: "notPositive", lineId: LINE_B, locationId: "quantity" }]);
  });

  it("maps a reason notAllowed to the reason problem", () => {
    expect(problemsFromServer({ reasonId: ["notAllowed"] }, [])).toEqual([
      { code: "reasonNotAllowed" },
    ]);
  });

  it("ignores codes and fields it does not show", () => {
    expect(
      problemsFromServer({ "lines[0].quantity": ["invalidNumber"], note: ["x"] }, [LINE_A]),
    ).toEqual([]);
    expect(problemsFromServer({ "lines[5].quantity": ["notPositive"] }, [LINE_A])).toEqual([]);
  });
});

describe("problemMessage for server problems", () => {
  it("says the quantity must be greater than 0", () => {
    expect(t(problemMessage({ code: "notPositive", lineId: LINE_A, locationId: "quantity" }))).toBe(
      "Die Menge muss größer als 0 sein.",
    );
  });

  it("says the reason cannot be chosen for corrections", () => {
    expect(t(problemMessage({ code: "reasonNotAllowed" }))).toBe(
      "Dieser Grund kann für Korrekturen nicht gewählt werden.",
    );
  });
});
