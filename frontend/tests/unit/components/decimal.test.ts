import { describe, expect, it } from "vitest";
import { parseDecimal } from "../../../src/components/decimal";

describe("parseDecimal", () => {
  it("accepts comma and point as decimal separator", () => {
    expect(parseDecimal("7,5")).toEqual({ value: 7.5, decimals: 1 });
    expect(parseDecimal("7.5")).toEqual({ value: 7.5, decimals: 1 });
  });

  it("accepts integers and trailing zeros and reports the decimal places", () => {
    expect(parseDecimal("20")).toEqual({ value: 20, decimals: 0 });
    expect(parseDecimal("20,00")).toEqual({ value: 20, decimals: 2 });
    expect(parseDecimal("  2,125 ")).toEqual({ value: 2.125, decimals: 3 });
  });

  it("rejects text, empty input and thousands separators", () => {
    expect(parseDecimal("abc")).toBeNull();
    expect(parseDecimal("")).toBeNull();
    expect(parseDecimal("   ")).toBeNull();
    expect(parseDecimal("1.000,5")).toBeNull();
    expect(parseDecimal("-5")).toBeNull();
    expect(parseDecimal("7,")).toBeNull();
  });
});
