import { describe, expect, it } from "vitest";
import { formatPercentage } from "../../../src/sections/admin/taxRates/formatPercentage";

// FR-007: German number format, no trailing zeros, no-break space before "%".
describe("formatPercentage", () => {
  it.each([
    [20, "20\u00a0%"],
    [7.5, "7,5\u00a0%"],
    [0, "0\u00a0%"],
    [13.25, "13,25\u00a0%"],
    [100, "100\u00a0%"],
    [10.0, "10\u00a0%"],
  ])("formats %s as %s", (value, expected) => {
    expect(formatPercentage(value)).toBe(expected);
  });

  it("uses a no-break space, never a plain one", () => {
    expect(formatPercentage(20)).not.toContain(" ");
  });
});
