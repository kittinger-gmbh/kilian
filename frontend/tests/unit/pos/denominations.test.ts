// Denomination helper of the closing screen (feature 010, T093/T098). The values come from the shared fixture
// (specs/010-pos-checkout/contracts/pos-math.json, copied to backend/tests/Fixtures); the counts are frontend-only.
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { describe, expect, it } from "vitest";
import {
  DENOMINATIONS,
  parseCount,
  subtotalCents,
  totalCents,
} from "../../../src/sections/pos/denominations";
import { denominationValueCents, type DenominationKey } from "../../../src/sections/pos/posMath";
import { t } from "../../../src/i18n/de";

const fixture = JSON.parse(
  readFileSync(
    resolve(import.meta.dirname, "../../../../backend/tests/Fixtures/pos-math.json"),
    "utf8",
  ),
) as { denominationsCents: Record<string, number> };

const fixtureSum = Object.values(fixture.denominationsCents).reduce((sum, cents) => sum + cents, 0);

describe("DENOMINATIONS", () => {
  it("lists the fifteen notes and coins of the fixture, largest first", () => {
    expect(DENOMINATIONS.map((denomination) => denomination.id)).toEqual(
      Object.keys(fixture.denominationsCents),
    );
    expect(DENOMINATIONS).toHaveLength(15);
  });

  it.each(DENOMINATIONS.map((denomination) => [denomination.id, denomination.cents] as const))(
    "%s is worth the fixture's cents",
    (id, cents) => {
      expect(cents).toBe(fixture.denominationsCents[id]);
      expect(cents).toBe(denominationValueCents(id as DenominationKey));
    },
  );

  it("labels every denomination with its German text", () => {
    expect(t(DENOMINATIONS[0]!.labelKey)).toBe("500 €");
    expect(t(DENOMINATIONS[DENOMINATIONS.length - 1]!.labelKey)).toBe("1 Cent");
  });
});

describe("subtotalCents", () => {
  it("is the value of one unit times the count", () => {
    expect(subtotalCents("n500", 2)).toBe(100000);
    expect(subtotalCents("c1", 0)).toBe(0);
  });
});

describe("totalCents", () => {
  it("sums the counts of a count sheet", () => {
    expect(totalCents({ n500: 2, c50: 1, c2: 3 })).toBe(100000 + 50 + 6);
  });

  it("is zero for an empty sheet", () => {
    expect(totalCents({})).toBe(0);
  });

  it("counts every denomination once to the sum of the fixture", () => {
    const once = Object.fromEntries(DENOMINATIONS.map(({ id }) => [id, 1]));
    expect(totalCents(once)).toBe(fixtureSum);
  });
});

describe("parseCount", () => {
  it("reads whole numbers from 0, an empty field is 0", () => {
    expect(parseCount("")).toBe(0);
    expect(parseCount("0")).toBe(0);
    expect(parseCount("12")).toBe(12);
  });

  it("refuses anything that is not a whole number from 0", () => {
    expect(parseCount("-1")).toBeNull();
    expect(parseCount("1,5")).toBeNull();
    expect(parseCount("1.5")).toBeNull();
    expect(parseCount("abc")).toBeNull();
  });
});
