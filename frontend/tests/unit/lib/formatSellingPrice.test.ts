import { describe, expect, it } from "vitest";
import { formatSellingPrice } from "../../../src/lib/formatSellingPrice";

const NBSP = "\u00a0";

describe("formatSellingPrice", () => {
  it.each([
    [3.5, `3,50${NBSP}€`],
    ["12", `12,00${NBSP}€`],
    [0, `0,00${NBSP}€`],
  ])("shows the stored price %j", (value, expected) => {
    expect(formatSellingPrice(value)).toBe(expected);
  });

  it("says freier Preis for a missing price, never 0,00 €", () => {
    expect(formatSellingPrice(null)).toBe("freier Preis");
  });
});
