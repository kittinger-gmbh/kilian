import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import {
  countedTotalCents,
  denominationValueCents,
  distributeCents,
  lineAmountCents,
  lineTotalCents,
  percentDiscountCents,
  quickSelectsCents,
  taxFromGrossCents,
  type DenominationKey,
} from "../../../src/sections/pos/posMath";

/** The shared vectors (research R7); the backend reads the same file from backend/tests/Fixtures. */
const fixture = JSON.parse(
  readFileSync(
    resolve(import.meta.dirname, "../../../../backend/tests/Fixtures/pos-math.json"),
    "utf8",
  ),
) as {
  lineAmount: { count: string; unitPrice: string; expected: string }[];
  lineTotal: { count: string; unitPrice: string; lineDiscount: string; expected: string }[];
  percentDiscount: { subtotal: string; percent: string; expected: string }[];
  distribution: { lineTotals: string[]; discount: string; expected: string[] }[];
  taxFromGross: { gross: string; rate: string; tax: string; net: string }[];
  quickSelects: { total: string; expected: string[] }[];
  denominationsCents: Record<string, number>;
};

/** "9.90" → 990, "-1.5" → -150 (for money: two decimals; for counts pass the tenths parser). */
function cents(value: string): number {
  const negative = value.startsWith("-");
  const [whole = "0", fraction = ""] = value.replace("-", "").split(".");
  const amount = Number(whole) * 100 + Number(fraction.padEnd(2, "0"));
  return negative ? -amount : amount;
}

/** "1.5" → 15, "-1" → -10 (counts have one decimal, decimal(5,1)). */
function tenths(value: string): number {
  const negative = value.startsWith("-");
  const [whole = "0", fraction = "0"] = value.replace("-", "").split(".");
  const amount = Number(whole) * 10 + Number(fraction.padEnd(1, "0"));
  return negative ? -amount : amount;
}

/** Cents back to the German-free "12.34" form of the fixture. */
function euros(value: number): string {
  const sign = value < 0 ? "-" : "";
  const abs = Math.abs(value);
  return `${sign}${Math.floor(abs / 100)}.${String(abs % 100).padStart(2, "0")}`;
}

describe("posMath against the shared vectors", () => {
  it.each(fixture.lineAmount)("lineAmount $count × $unitPrice = $expected", (v) => {
    expect(euros(lineAmountCents(tenths(v.count), cents(v.unitPrice)))).toBe(v.expected);
  });

  it.each(fixture.lineTotal)("lineTotal $count × $unitPrice − $lineDiscount = $expected", (v) => {
    expect(euros(lineTotalCents(tenths(v.count), cents(v.unitPrice), cents(v.lineDiscount)))).toBe(
      v.expected,
    );
  });

  it.each(fixture.percentDiscount)("percentDiscount $percent % of $subtotal = $expected", (v) => {
    expect(euros(percentDiscountCents(cents(v.subtotal), Number(v.percent)))).toBe(v.expected);
  });

  it.each(fixture.taxFromGross)("taxFromGross $gross at $rate % = tax $tax", (v) => {
    const result = taxFromGrossCents(cents(v.gross), Number(v.rate));
    expect(euros(result.taxCents)).toBe(v.tax);
    expect(euros(result.netCents)).toBe(v.net);
  });

  it.each(fixture.quickSelects)("quickSelects for $total", (v) => {
    expect(quickSelectsCents(cents(v.total)).map(euros)).toEqual(v.expected);
  });

  it.each(fixture.distribution)("distribution of $discount over $lineTotals", (v) => {
    const totals = v.lineTotals.map(cents);
    expect(distributeCents(totals, cents(v.discount)).map(euros)).toEqual(v.expected);
  });
});

describe("distribution properties", () => {
  const cases = fixture.distribution.map((v) => ({
    totals: v.lineTotals.map(cents),
    discount: cents(v.discount),
  }));
  // Extra cases: ties and a larger basket.
  cases.push({ totals: [1000, 1000, 1000, 1000, 1000, 1000, 1000], discount: 999 });
  cases.push({ totals: [333, 333, 333], discount: 1 });

  it.each(cases)(
    "shares sum exactly to the discount for $totals / $discount",
    ({ totals, discount }) => {
      const shares = distributeCents(totals, discount);
      expect(shares.reduce((sum, share) => sum + share, 0)).toBe(discount);
    },
  );

  it.each(cases)(
    "no share is negative and none is more than a cent from its exact share",
    ({ totals, discount }) => {
      const subtotal = totals.reduce((sum, total) => sum + total, 0);
      const shares = distributeCents(totals, discount);
      shares.forEach((share, index) => {
        expect(share).toBeGreaterThanOrEqual(0);
        const exact = (discount * (totals[index] ?? 0)) / subtotal;
        expect(Math.abs(share - exact)).toBeLessThan(1);
      });
    },
  );

  it("gives a tie to the first line in basket order", () => {
    // Two identical lines and one cent to distribute: the first line gets it.
    expect(distributeCents([500, 500], 1)).toEqual([1, 0]);
  });
});

describe("denominations (closing screen)", () => {
  it.each(Object.entries(fixture.denominationsCents))("%s is worth %i cents", (key, value) => {
    expect(denominationValueCents(key as DenominationKey)).toBe(value);
  });

  it("sums a count sheet to the counted total in cents", () => {
    expect(countedTotalCents({ n500: 2, c50: 1, c2: 3 })).toBe(100000 + 50 + 6);
  });
});
