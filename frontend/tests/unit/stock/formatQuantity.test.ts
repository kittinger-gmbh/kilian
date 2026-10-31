import { describe, expect, it } from "vitest";
import { parseQuantity } from "../../../src/components/decimal";
import { formatQuantity, formatSignedQuantity } from "../../../src/sections/stock/formatQuantity";

describe("formatQuantity", () => {
  it("formats whole numbers without decimals", () => {
    expect(formatQuantity(15)).toBe("15");
  });

  it("uses a decimal comma and at most three decimals", () => {
    expect(formatQuantity(2.5)).toBe("2,5");
    expect(formatQuantity(1234.125)).toBe("1.234,125");
  });
});

describe("formatSignedQuantity", () => {
  it("shows a plus for increases and a true minus for decreases", () => {
    expect(formatSignedQuantity(3)).toBe("+3");
    expect(formatSignedQuantity(-2)).toBe("−2");
  });
});

describe("parseQuantity", () => {
  it("accepts a comma and a point as decimal separator", () => {
    expect(parseQuantity("2,5")).toBe(2.5);
    expect(parseQuantity("2.5")).toBe(2.5);
  });

  it("refuses more than three decimals", () => {
    expect(parseQuantity("1,2345")).toBeNull();
    expect(parseQuantity("1.2345")).toBeNull();
  });
});
