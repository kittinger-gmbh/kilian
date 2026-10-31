import { describe, expect, it } from "vitest";
import { formatEuro } from "../../../src/sections/articles/formatEuro";

// Intl puts a no-break space between the amount and the euro sign.
const NBSP = " ";

describe("formatEuro", () => {
  it("formats a price with a comma and two decimals", () => {
    expect(formatEuro(9.9)).toBe(`9,90${NBSP}€`);
  });

  it("keeps the leading zero of values below one euro", () => {
    expect(formatEuro(0.1)).toBe(`0,10${NBSP}€`);
  });

  it("groups thousands with a point", () => {
    expect(formatEuro(99999.99)).toBe(`99.999,99${NBSP}€`);
  });
});
