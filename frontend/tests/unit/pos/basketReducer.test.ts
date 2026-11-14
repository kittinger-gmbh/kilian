// Red until T070 (frontend/src/sections/pos/basketReducer.ts): the reducer is a stub that returns the state unchanged.
// Rules: research R7 (posMath), spec FR-014–FR-022, ui-routes "Sales screen" and "Basket line".
import { describe, expect, it } from "vitest";
import {
  basketReducer,
  basketTotals,
  initialBasket,
  type BasketAction,
  type BasketArticle,
  type BasketState,
} from "../../../src/sections/pos/basketReducer";

const KERZE: BasketArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000d1",
  name: "Stumpenkerze rot",
  ean: "4006381333931",
  sellingPrice: 9.9,
};
const BUCH: BasketArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000d3",
  name: "Kochbuch",
  ean: "9783161484100",
  sellingPrice: 10,
};

const add = (article: BasketArticle, lineId = "l1"): BasketAction => ({
  type: "add",
  lineId,
  article,
});
const setCount = (text: string, lineId = "l1"): BasketAction => ({
  type: "setCount",
  lineId,
  text,
});
const step = (delta: 1 | -1, lineId = "l1"): BasketAction => ({ type: "step", lineId, delta });

function run(actions: BasketAction[], start: BasketState = initialBasket): BasketState {
  return actions.reduce(basketReducer, start);
}

/** The count in tenths of the first line. */
const countOf = (state: BasketState) => state.lines[0]?.countTenths;

describe("basket: scanning and adding", () => {
  it("adds a scanned article with count 1 at its price, frozen in cents", () => {
    const state = run([add(KERZE)]);
    expect(state.lines).toHaveLength(1);
    expect(state.lines[0]).toMatchObject({
      articleId: KERZE.id,
      name: "Stumpenkerze rot",
      unitPriceCents: 990,
      countTenths: 10,
      lineDiscountCents: 0,
    });
  });

  it("raises the existing line by 1 instead of adding a second line", () => {
    const state = run([add(KERZE, "l1"), add(KERZE, "l2")]);
    expect(state.lines).toHaveLength(1);
    expect(countOf(state)).toBe(20);
  });

  it("keeps the price of a line when the article's price changed later", () => {
    const state = run([add(KERZE), add({ ...KERZE, sellingPrice: 12 }, "l2")]);
    expect(state.lines[0]?.unitPriceCents).toBe(990);
  });

  it("raises a return line by 1 and skips 0 (−1 → 1)", () => {
    const state = run([add(KERZE), step(-1), add(KERZE, "l2")]);
    expect(countOf(state)).toBe(10);
  });
});

describe("basket: plus and minus", () => {
  it("steps by one unit from 1 to 2 and from 1,5 to 0,5", () => {
    expect(countOf(run([add(KERZE), step(1)]))).toBe(20);
    expect(countOf(run([add(KERZE), setCount("1,5"), step(-1)]))).toBe(5);
  });

  it("skips 0 going down: 1 − 1 → −1", () => {
    expect(countOf(run([add(KERZE), step(-1)]))).toBe(-10);
  });

  it("skips 0 going up: −1 + 1 → 1", () => {
    expect(countOf(run([add(KERZE), step(-1), step(1)]))).toBe(10);
  });
});

describe("basket: direct count entry", () => {
  it("accepts one decimal with a comma or a point", () => {
    expect(countOf(run([add(KERZE), setCount("1,5")]))).toBe(15);
    expect(countOf(run([add(KERZE), setCount("1.5")]))).toBe(15);
  });

  it("accepts whole numbers and negative counts", () => {
    expect(countOf(run([add(KERZE), setCount("2")]))).toBe(20);
    expect(countOf(run([add(KERZE), setCount("-2,5")]))).toBe(-25);
  });

  it("accepts the range up to ±999,9", () => {
    expect(countOf(run([add(KERZE), setCount("999,9")]))).toBe(9999);
    expect(countOf(run([add(KERZE), setCount("-999,9")]))).toBe(-9999);
  });

  it("refuses 0, more than 999,9, more than one decimal and text", () => {
    const before = run([add(KERZE), setCount("1,5")]);
    for (const text of ["0", "1000", "1,25", "abc", ""]) {
      expect(run([add(KERZE), setCount("1,5"), setCount(text)])).toEqual(before);
    }
  });
});

describe("basket: removal", () => {
  it("removes the line and keeps the order of the others", () => {
    const state = run([add(KERZE, "l1"), add(BUCH, "l2"), { type: "remove", lineId: "l1" }]);
    expect(state.lines.map((line) => line.id)).toEqual(["l2"]);
  });
});

describe("basket: line discount", () => {
  it("sets a line discount in cents", () => {
    const state = run([add(KERZE), { type: "setLineDiscount", lineId: "l1", cents: 100 }]);
    expect(state.lines[0]?.lineDiscountCents).toBe(100);
  });

  it("refuses 0, negative and more than the line amount (count 1 × 9,90 €)", () => {
    const before = run([add(KERZE)]);
    expect(run([add(KERZE), { type: "setLineDiscount", lineId: "l1", cents: 0 }])).toEqual(before);
    expect(run([add(KERZE), { type: "setLineDiscount", lineId: "l1", cents: -5 }])).toEqual(before);
    expect(run([add(KERZE), { type: "setLineDiscount", lineId: "l1", cents: 991 }])).toEqual(
      before,
    );
  });

  it("accepts a discount equal to the line amount and allows it on a return line", () => {
    const full = run([add(KERZE), { type: "setLineDiscount", lineId: "l1", cents: 990 }]);
    expect(full.lines[0]?.lineDiscountCents).toBe(990);
    const ret = run([add(KERZE), step(-1), { type: "setLineDiscount", lineId: "l1", cents: 990 }]);
    expect(ret.lines[0]?.lineDiscountCents).toBe(990);
  });

  it("removes a line discount with null", () => {
    const state = run([
      add(KERZE),
      { type: "setLineDiscount", lineId: "l1", cents: 100 },
      { type: "setLineDiscount", lineId: "l1", cents: null },
    ]);
    expect(state.lines[0]?.lineDiscountCents).toBe(0);
  });
});

describe("basket: totals (posMath)", () => {
  it("computes the line total from count and price: 1,5 × 10,00 € less 1,00 € discount is 14,00 €", () => {
    const state = run([
      add(BUCH),
      setCount("1,5"),
      { type: "setLineDiscount", lineId: "l1", cents: 100 },
    ]);
    expect(basketTotals(state).subtotalCents).toBe(1400);
  });

  it("adds up the lines: subtotal, line discounts and total without a transaction discount", () => {
    const state = run([
      add(KERZE),
      { type: "setLineDiscount", lineId: "l1", cents: 100 },
      add(BUCH, "l2"),
      setCount("1,5", "l2"),
    ]);
    expect(basketTotals(state)).toEqual({
      subtotalCents: 2390,
      lineDiscountsCents: 100,
      transactionDiscountCents: 0,
      totalCents: 2390,
    });
  });

  it("applies a percentage transaction discount to the subtotal (10 % of 23,90 € is 2,39 €)", () => {
    const state = run([
      add(KERZE),
      { type: "setLineDiscount", lineId: "l1", cents: 100 },
      add(BUCH, "l2"),
      setCount("1,5", "l2"),
      { type: "setDiscount", discount: { kind: "percent", percent: 10 } },
    ]);
    expect(basketTotals(state)).toMatchObject({
      subtotalCents: 2390,
      transactionDiscountCents: 239,
      totalCents: 2151,
    });
  });

  it("applies an amount transaction discount (3,00 €)", () => {
    const state = run([
      add(KERZE),
      { type: "setDiscount", discount: { kind: "amount", cents: 300 } },
    ]);
    expect(basketTotals(state).totalCents).toBe(690);
  });

  it("refuses a transaction discount while the basket has a return line", () => {
    const state = run([
      add(KERZE),
      add(BUCH, "l2"),
      step(-1, "l2"),
      step(-1, "l2"),
      { type: "setDiscount", discount: { kind: "percent", percent: 10 } },
    ]);
    expect(state.discount).toBeNull();
  });

  it("has totals of 0 for an empty basket", () => {
    expect(basketTotals(initialBasket)).toEqual({
      subtotalCents: 0,
      lineDiscountsCents: 0,
      transactionDiscountCents: 0,
      totalCents: 0,
    });
  });
});

describe("basket: reset", () => {
  it("empties the basket when the sale is discarded", () => {
    expect(run([add(KERZE), { type: "discard" }])).toEqual(initialBasket);
  });

  it("empties the basket after the sale was finalized", () => {
    expect(
      run([
        add(KERZE),
        { type: "setDiscount", discount: { kind: "amount", cents: 100 } },
        { type: "finalized" },
      ]),
    ).toEqual(initialBasket);
  });
});

// T116 (US6): transaction discount rules of FR-020 and FR-022. Red where the reducer does not enforce them yet.
describe("basket: transaction discount rules (US6)", () => {
  it("recalculates a percent discount when the lines change: 10 % of 20,00 € is 2,00 €", () => {
    const state = run([
      add(BUCH),
      { type: "setDiscount", discount: { kind: "percent", percent: 10 } },
      setCount("2"),
    ]);
    expect(basketTotals(state)).toMatchObject({
      subtotalCents: 2000,
      transactionDiscountCents: 200,
      totalCents: 1800,
    });
  });

  it("keeps an amount discount when the lines change and it still fits the subtotal", () => {
    const state = run([
      add(BUCH),
      { type: "setDiscount", discount: { kind: "amount", cents: 300 } },
      setCount("2"),
    ]);
    expect(state.discount).toEqual({ kind: "amount", cents: 300 });
    expect(basketTotals(state).totalCents).toBe(1700);
  });

  it("removes an amount discount that exceeds the subtotal after a line change", () => {
    // Subtotal 10,00 €, discount 5,00 € fits; 0,4 units make the subtotal 4,00 € and the discount no longer fits.
    const state = run([
      add(BUCH),
      { type: "setDiscount", discount: { kind: "amount", cents: 500 } },
      setCount("0,4"),
    ]);
    expect(state.discount).toBeNull();
  });

  it("refuses an amount discount above the subtotal when it is set", () => {
    const state = run([
      add(BUCH),
      { type: "setDiscount", discount: { kind: "amount", cents: 1001 } },
    ]);
    expect(state.discount).toBeNull();
  });

  it("refuses an amount discount of 0 or less", () => {
    for (const cents of [0, -100]) {
      const state = run([add(BUCH), { type: "setDiscount", discount: { kind: "amount", cents } }]);
      expect(state.discount).toBeNull();
    }
  });

  it("refuses a percent discount outside 0 to 100", () => {
    for (const percent of [0, -5, 100.5]) {
      const state = run([
        add(BUCH),
        { type: "setDiscount", discount: { kind: "percent", percent } },
      ]);
      expect(state.discount).toBeNull();
    }
  });

  it("refuses a percent discount with more than two decimals", () => {
    const state = run([
      add(BUCH),
      { type: "setDiscount", discount: { kind: "percent", percent: 10.555 } },
    ]);
    expect(state.discount).toBeNull();
  });

  it("refuses a transaction discount while the basket has a return line, and drops an existing one", () => {
    const withReturn = run([
      add(BUCH),
      { type: "setDiscount", discount: { kind: "percent", percent: 10 } },
      add(KERZE, "l2"),
      step(-1, "l2"),
      step(-1, "l2"),
    ]);
    expect(withReturn.discount).toBeNull();
    expect(
      run([add(BUCH), step(-1), { type: "setDiscount", discount: { kind: "amount", cents: 100 } }])
        .discount,
    ).toBeNull();
  });
});
