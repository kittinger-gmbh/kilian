import { describe, expect, it } from "vitest";
import { formatLabelPrice } from "../../../src/sections/labels/formatLabelPrice";

// Contract (specs/006-label-printing/contracts/ui-routes.md, "Quantity dialog"): the price on the label is
// shown as "€ 9,90" (de-DE, thousands separator ".", two decimals). The same vectors are asserted in the
// backend (LabelPriceTests), so both sides print the same text.

describe("formatLabelPrice", () => {
  it.each([
    [9.9, "€ 9,90"],
    [1234.5, "€ 1.234,50"],
    [99999.99, "€ 99.999,99"],
    [0.5, "€ 0,50"],
  ])("formats %s as %s", (price, expected) => {
    expect(formatLabelPrice(price)).toBe(expected);
  });
});
