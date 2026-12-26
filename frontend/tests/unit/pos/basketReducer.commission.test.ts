// Feature 017, US3 (research R9, spec FR-029 to FR-032): lines per article and price for commission goods, and the
// correction of an entered price.
import { describe, expect, it } from "vitest";
import {
  basketFromSale,
  basketReducer,
  basketTotals,
  initialBasket,
  type BasketAction,
  type BasketArticle,
  type BasketState,
} from "../../../src/sections/pos/basketReducer";
import { toSale } from "../../../src/sections/pos/paymentRequest";

const FREE: BasketArticle = {
  id: "0195f6a0-0000-7000-8000-00000000f102",
  name: "Karten, freier Preis",
  ean: null,
  sellingPrice: 4.2,
  isCommission: true,
  priceEntered: true,
};
const STORED: BasketArticle = {
  id: "0195f6a0-0000-7000-8000-00000000f101",
  name: "Karten 3,50 €",
  ean: null,
  sellingPrice: 3.5,
  isCommission: true,
};
const KERZE: BasketArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000d1",
  name: "Stumpenkerze rot",
  ean: null,
  sellingPrice: 9.9,
};

const at = (sellingPrice: number): BasketArticle => ({ ...FREE, sellingPrice });
const add = (article: BasketArticle, lineId: string): BasketAction => ({
  type: "add",
  lineId,
  article,
});
const price = (cents: number, lineId = "l1"): BasketAction => ({
  type: "setUnitPrice",
  lineId,
  cents,
});
const run = (actions: BasketAction[], start: BasketState = initialBasket) =>
  actions.reduce(basketReducer, start);
const shown = (state: BasketState) =>
  state.lines.map((line) => [line.id, line.unitPriceCents, line.countTenths]);

describe("basket: commission articles merge by article and price", () => {
  it("raises the line at the same price and opens a line at another price", () => {
    const state = run([add(at(4.2), "l1"), add(at(4.2), "l2"), add(at(5), "l3")]);
    expect(shown(state)).toEqual([
      ["l1", 420, 20],
      ["l3", 500, 10],
    ]);
    expect(state.lines.every((line) => line.isCommission && line.priceEntered)).toBe(true);
  });

  it("raises the first of several lines at the same price", () => {
    // Two lines at 4,20: the second one was corrected from 5,00.
    const state = run([add(at(4.2), "l1"), add(at(5), "l2"), price(420, "l2"), add(at(4.2), "l3")]);
    expect(shown(state)).toEqual([
      ["l1", 420, 20],
      ["l2", 420, 10],
    ]);
  });

  it("merges a stored price the same way and marks it as not entered", () => {
    const state = run([
      add(STORED, "l1"),
      add(STORED, "l2"),
      add({ ...STORED, sellingPrice: 4 }, "l3"),
    ]);
    expect(shown(state)).toEqual([
      ["l1", 350, 20],
      ["l3", 400, 10],
    ]);
    expect(state.lines[0]!.priceEntered).toBe(false);
  });

  it("merges a normal article by article alone, as before", () => {
    const state = run([add(KERZE, "l1"), add({ ...KERZE, sellingPrice: 11 }, "l2")]);
    expect(shown(state)).toEqual([["l1", 990, 20]]);
  });
});

describe("basket: correcting an entered price", () => {
  it("sets the price and recalculates the line and the totals", () => {
    const state = run([add(at(5), "l1"), add(at(5), "l2"), price(600)]);
    expect(shown(state)).toEqual([["l1", 600, 20]]);
    expect(basketTotals(state).totalCents).toBe(1200);
  });

  it("keeps lines separate when the corrected price equals another line's price", () => {
    const state = run([add(at(4.2), "l1"), add(at(5), "l2"), price(420, "l2")]);
    expect(state.lines).toHaveLength(2);
  });

  it("recalculates a percentage line discount and a customer default", () => {
    const entered = run([
      add(at(10), "l1"),
      { type: "enterLineDiscount", lineId: "l1", discount: { kind: "percent", percent: 10 } },
      price(2000),
    ]);
    expect(entered.lines[0]!.lineDiscountCents).toBe(200);

    const customer = run([
      {
        type: "setCustomer",
        customer: { id: "c", displayName: "A", discountLevelName: "S", discountPercent: 5 },
      },
      add(at(10), "l1"),
      price(2000),
    ]);
    expect(customer.lines[0]!.lineDiscountCents).toBe(100);
  });

  it("refuses a price whose line amount is below a euro line discount", () => {
    const before = run([
      add(at(5), "l1"),
      { type: "enterLineDiscount", lineId: "l1", discount: { kind: "amount", cents: 300 } },
    ]);
    expect(run([price(299)], before)).toBe(before);
    expect(run([price(300)], before).lines[0]!.unitPriceCents).toBe(300);
    // With a count of 2 the line amount is what counts, also for a return.
    const two = run([{ type: "setCount", lineId: "l1", text: "-2" }], before);
    expect(run([price(149)], two)).toBe(two);
    expect(run([price(150)], two).lines[0]!.unitPriceCents).toBe(150);
  });

  it("drops a transaction discount that no longer fits", () => {
    const state = run([
      add(at(10), "l1"),
      { type: "setDiscount", discount: { kind: "amount", cents: 800 } },
    ]);
    expect(run([price(900)], state).discount).toEqual({ kind: "amount", cents: 800 });
    expect(run([price(700)], state).discount).toBeNull();
  });

  it("leaves the basket unchanged for a stored price, an unknown line and a price out of range", () => {
    const state = run([add(STORED, "l1"), add(at(5), "l2")]);
    expect(run([price(100, "l1")], state)).toBe(state);
    expect(run([price(100, "nope")], state)).toBe(state);
    for (const cents of [0, -1, 10_000_000, 1.5]) {
      expect(run([price(cents, "l2")], state)).toBe(state);
    }
  });
});

describe("basket: priceEntered in the sale request", () => {
  it("is sent for an entered price only and survives a restored card payment", () => {
    const state = run([add(at(4.2), "l1"), add(STORED, "l2"), add(KERZE, "l3")]);
    const sale = toSale("0195f6a0-0000-7000-8000-000000000999", state, null, "card");
    expect(sale.lines!.map((line) => line.priceEntered)).toEqual([true, undefined, undefined]);
    expect("priceEntered" in sale.lines![1]!).toBe(false);

    let next = 0;
    const restored = basketFromSale(sale, new Map(), "Artikel", () => `r${++next}`);
    expect(restored.lines.map((line) => line.priceEntered)).toEqual([true, false, false]);
    // The restored entered price can still be corrected, and the article still merges by price.
    expect(run([price(500, "r1")], restored).lines[0]!.unitPriceCents).toBe(500);
    expect(run([add(at(4.2), "l9")], restored).lines[0]!.countTenths).toBe(20);
    expect(run([add(at(5), "l9")], restored).lines).toHaveLength(4);
  });
});
