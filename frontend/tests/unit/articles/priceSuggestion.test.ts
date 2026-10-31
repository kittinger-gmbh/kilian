import { describe, expect, it } from "vitest";
import { suggest } from "../../../src/sections/articles/priceSuggestion";

// Amounts in cents, the factor in hundredths ("2,50" is 250).
describe("suggest", () => {
  it("multiplies the buying price by the factor", () => {
    expect(suggest(396, 250)).toBe(990);
  });

  it("rounds up to the next 10 cents from half a 10-cent step", () => {
    expect(suggest(398, 250)).toBe(1000);
  });

  it("rounds to the nearest 10 cents, half up", () => {
    expect(suggest(123, 250)).toBe(310);
  });

  it("never suggests less than 10 cents", () => {
    expect(suggest(1, 100)).toBe(10);
  });

  it("returns a multiple of 10 cents", () => {
    for (const [buying, factor] of [
      [1, 137],
      [555, 333],
      [7777, 199],
      [123456, 250],
    ] as const) {
      const cents = suggest(buying, factor);
      expect(typeof cents === "number" && cents % 10).toBe(0);
    }
  });

  it("reports a suggestion above the maximum of 99.999,99 euro instead of a price", () => {
    expect(suggest(9999999, 999)).toEqual({ exceedsMaximum: true });
  });
});
