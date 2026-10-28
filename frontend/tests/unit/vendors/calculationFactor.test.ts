import { describe, expect, it } from "vitest";
import {
  formatCalculationFactor,
  parseCalculationFactor,
} from "../../../src/sections/admin/vendors/calculationFactor";

// Assumed API (implemented by T034):
//   parseCalculationFactor(text: string): number | null
//     accepts "," or "." as decimal separator; returns null for anything else (letters, "1.000,5", empty text)
//   formatCalculationFactor(value: number): string
//     Intl.NumberFormat("de-DE", { minimumFractionDigits: 2, maximumFractionDigits: 2 }), e.g. 2.5 -> "2,50"

describe("parseCalculationFactor", () => {
  it("accepts a comma as decimal separator", () => {
    expect(parseCalculationFactor("2,5")).toBe(2.5);
  });

  it("accepts a point as decimal separator", () => {
    expect(parseCalculationFactor("2.5")).toBe(2.5);
  });

  it("rejects text that is not a number", () => {
    expect(parseCalculationFactor("abc")).toBeNull();
  });

  it("rejects a thousands separator", () => {
    expect(parseCalculationFactor("1.000,5")).toBeNull();
  });

  it("rejects empty text", () => {
    expect(parseCalculationFactor("")).toBeNull();
  });
});

describe("formatCalculationFactor", () => {
  it("formats with a comma and two decimal places", () => {
    expect(formatCalculationFactor(2.5)).toBe("2,50");
  });

  it("always shows two decimal places", () => {
    expect(formatCalculationFactor(1)).toBe("1,00");
  });
});
