// Red until T077 (frontend/src/sections/pos/basketReducer.ts): the customer state and its line discounts.
// Rules: spec FR-025–FR-027b, research R5 (client computes, rounding as posMath), tasks T058.
import { describe, expect, it } from "vitest";
import {
  basketReducer,
  basketTotals,
  customerDiscountCents,
  initialBasket,
  type BasketAction,
  type BasketArticle,
  type BasketState,
  type CustomerSnapshot,
} from "../../../src/sections/pos/basketReducer";

const KERZE: BasketArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000d1",
  name: "Stumpenkerze rot",
  ean: "4006381333931",
  sellingPrice: 9.9,
};
const DUFT: BasketArticle = {
  id: "0195f6a0-0000-7000-8000-0000000000d3",
  name: "Duftkerze",
  ean: "9783161484100",
  sellingPrice: 5,
  customerDiscountEligible: false,
};
const ERIKA: CustomerSnapshot = {
  id: "0195f6a0-0000-7000-8000-0000000000c1",
  displayName: "Erika Muster",
  discountLevelName: "Stammkunde",
  discountPercent: 10,
};
const MAX: CustomerSnapshot = {
  id: "0195f6a0-0000-7000-8000-0000000000c2",
  displayName: "Max Beispiel",
  discountLevelName: "Vielkunde",
  discountPercent: 15,
};
describe("the name of a restored customer", () => {
  it("sets the display name of the linked customer when the id still matches", () => {
    const start: BasketState = { ...initialBasket, customer: { ...ERIKA, displayName: "Kunde" } };
    const next = basketReducer(start, {
      type: "setCustomerName",
      customerId: ERIKA.id,
      name: "Erika Muster",
    });
    expect(next.customer?.displayName).toBe("Erika Muster");
    expect(next.customer?.discountPercent).toBe(10);
  });

  it("ignores a name of another customer", () => {
    const start: BasketState = { ...initialBasket, customer: { ...ERIKA, displayName: "Kunde" } };
    const next = basketReducer(start, {
      type: "setCustomerName",
      customerId: MAX.id,
      name: "Max Beispiel",
    });
    expect(next).toBe(start);
  });

  it("ignores a name when no customer is linked", () => {
    const next = basketReducer(initialBasket, {
      type: "setCustomerName",
      customerId: ERIKA.id,
      name: "Erika Muster",
    });
    expect(next).toBe(initialBasket);
  });
});

const NULL_LEVEL: CustomerSnapshot = { ...ERIKA, discountLevelName: "Basis", discountPercent: 0 };

const add = (article: BasketArticle, lineId = "l1"): BasketAction => ({
  type: "add",
  lineId,
  article,
});
const link = (customer: CustomerSnapshot): BasketAction => ({ type: "setCustomer", customer });
const unlink: BasketAction = { type: "removeCustomer" };
const enter = (
  discount: { kind: "amount"; cents: number } | { kind: "percent"; percent: number } | null,
  lineId = "l1",
): BasketAction => ({ type: "enterLineDiscount", lineId, discount });

function run(actions: BasketAction[], start: BasketState = initialBasket): BasketState {
  return actions.reduce(basketReducer, start);
}

const line = (state: BasketState, index = 0) => {
  const found = state.lines[index];
  if (!found) throw new Error("no line");
  return found;
};

describe("linking a customer", () => {
  it("sets the default percent on every eligible line and keeps the snapshot", () => {
    const state = run([add(KERZE, "l1"), add(DUFT, "l2"), link(ERIKA)]);
    expect(state.customer).toEqual(ERIKA);
    expect(line(state, 0)).toMatchObject({
      lineDiscountCents: 99,
      discount: { kind: "percent", percent: 10, source: "customer" },
    });
    expect(line(state, 1)).toMatchObject({ lineDiscountCents: 0, discount: null });
  });

  it("gives lines added later the default, and none to an ineligible article", () => {
    const state = run([link(ERIKA), add(KERZE, "l1"), add(DUFT, "l2")]);
    expect(line(state, 0).discount).toEqual({ kind: "percent", percent: 10, source: "customer" });
    expect(line(state, 0).lineDiscountCents).toBe(99);
    expect(line(state, 1).discount).toBeNull();
    expect(line(state, 1).customerDiscountEligible).toBe(false);
  });

  it("gives an eligible return line the default at the discounted refund", () => {
    const state = run([link(ERIKA), add(KERZE), { type: "setCount", lineId: "l1", text: "-1" }]);
    expect(line(state).discount).toEqual({ kind: "percent", percent: 10, source: "customer" });
    expect(basketTotals(state).subtotalCents).toBe(-891);
  });

  it("links a 0 % level without discount lines", () => {
    const state = run([add(KERZE), link(NULL_LEVEL)]);
    expect(state.customer).toEqual(NULL_LEVEL);
    expect(line(state).discount).toBeNull();
    expect(line(state).lineDiscountCents).toBe(0);
  });

  it("keeps the percent on a count change and recomputes the euro amount", () => {
    const state = run([link(ERIKA), add(KERZE), { type: "step", lineId: "l1", delta: 1 }]);
    expect(line(state).countTenths).toBe(20);
    expect(line(state).discount).toEqual({ kind: "percent", percent: 10, source: "customer" });
    expect(line(state).lineDiscountCents).toBe(198);
  });

  it("totals: davon Kundenrabatt is the sum of the customer defaults", () => {
    const state = run([link(ERIKA), add(KERZE, "l1"), add(DUFT, "l2")]);
    const totals = basketTotals(state);
    expect(customerDiscountCents(state)).toBe(99);
    expect(totals.subtotalCents).toBe(891 + 500);
  });
});

describe("entered discounts", () => {
  it("replaces the default by an entered percent", () => {
    const state = run([link(ERIKA), add(KERZE), enter({ kind: "percent", percent: 15 })]);
    expect(line(state).discount).toEqual({ kind: "percent", percent: 15, source: "entered" });
    expect(line(state).lineDiscountCents).toBe(149);
    expect(customerDiscountCents(state)).toBe(0);
  });

  it("replaces the default by an entered amount, which stays the amount on a count change", () => {
    const state = run([
      link(ERIKA),
      add(KERZE),
      enter({ kind: "amount", cents: 200 }),
      { type: "step", lineId: "l1", delta: 1 },
    ]);
    expect(line(state).discount).toEqual({ kind: "amount", cents: 200, source: "entered" });
    expect(line(state).lineDiscountCents).toBe(200);
  });

  it("lets an ineligible line take a manual discount", () => {
    const state = run([link(ERIKA), add(DUFT), enter({ kind: "amount", cents: 100 })]);
    expect(line(state).lineDiscountCents).toBe(100);
  });

  it("refuses an amount above the line amount and a percent above 100", () => {
    const base = run([link(ERIKA), add(KERZE)]);
    expect(basketReducer(base, enter({ kind: "amount", cents: 991 }))).toBe(base);
    expect(basketReducer(base, enter({ kind: "percent", percent: 100.5 }))).toBe(base);
    expect(basketReducer(base, enter({ kind: "percent", percent: 12.345 }))).toBe(base);
  });

  it("works without a customer: an entered percent is an entered discount", () => {
    const state = run([add(KERZE), enter({ kind: "percent", percent: 10 })]);
    expect(line(state).discount).toEqual({ kind: "percent", percent: 10, source: "entered" });
    expect(line(state).lineDiscountCents).toBe(99);
  });
});

describe("removed discount (discountRemoved)", () => {
  it("entering 0 removes the default and sets the flag", () => {
    const state = run([link(ERIKA), add(KERZE), enter({ kind: "amount", cents: 0 })]);
    expect(line(state).discount).toBeNull();
    expect(line(state).discountRemoved).toBe(true);
    expect(line(state).lineDiscountCents).toBe(0);
  });

  it("entering null removes as well", () => {
    const state = run([link(ERIKA), add(KERZE), enter(null)]);
    expect(line(state).discountRemoved).toBe(true);
    expect(line(state).lineDiscountCents).toBe(0);
  });

  it("stays removed on count change, replace, remove and re-link", () => {
    const removed = run([link(ERIKA), add(KERZE), enter({ kind: "amount", cents: 0 })]);
    const after = run(
      [{ type: "step", lineId: "l1", delta: 1 }, link(MAX), unlink, link(ERIKA)],
      removed,
    );
    expect(line(after).discount).toBeNull();
    expect(line(after).discountRemoved).toBe(true);
    expect(line(after).lineDiscountCents).toBe(0);
  });

  it("a new entered discount clears the flag", () => {
    const state = run([
      link(ERIKA),
      add(KERZE),
      enter({ kind: "percent", percent: 0 }),
      enter({ kind: "percent", percent: 5 }),
    ]);
    expect(line(state).discountRemoved).toBe(false);
    expect(line(state).discount).toEqual({ kind: "percent", percent: 5, source: "entered" });
  });

  it("a line added anew after remove gets the default again", () => {
    const state = run([
      link(ERIKA),
      add(KERZE),
      enter(null),
      { type: "remove", lineId: "l1" },
      add(KERZE, "l2"),
    ]);
    expect(line(state).discount).toEqual({ kind: "percent", percent: 10, source: "customer" });
  });
});

describe("replacing and removing the customer", () => {
  it("replace swaps the percentages of the customer defaults and keeps entered ones", () => {
    const state = run([
      add(KERZE, "l1"),
      add(DUFT, "l2"),
      { ...add({ ...KERZE, id: "x", name: "Dritte" }, "l3") },
      link(ERIKA),
      enter({ kind: "amount", cents: 100 }, "l3"),
      link(MAX),
    ]);
    expect(state.customer).toEqual(MAX);
    expect(line(state, 0).discount).toEqual({ kind: "percent", percent: 15, source: "customer" });
    expect(line(state, 0).lineDiscountCents).toBe(149);
    expect(line(state, 1).discount).toBeNull();
    expect(line(state, 2).discount).toEqual({ kind: "amount", cents: 100, source: "entered" });
  });

  it("replace by a 0 % level drops the customer defaults", () => {
    const state = run([link(ERIKA), add(KERZE), link(NULL_LEVEL)]);
    expect(line(state).discount).toBeNull();
    expect(line(state).lineDiscountCents).toBe(0);
  });

  it("remove drops the defaults and keeps entered discounts", () => {
    const state = run([
      add(KERZE, "l1"),
      add({ ...KERZE, id: "x", name: "Zweite" }, "l2"),
      link(ERIKA),
      enter({ kind: "percent", percent: 20 }, "l2"),
      unlink,
    ]);
    expect(state.customer).toBeNull();
    expect(line(state, 0).discount).toBeNull();
    expect(line(state, 0).lineDiscountCents).toBe(0);
    expect(line(state, 1).discount).toEqual({ kind: "percent", percent: 20, source: "entered" });
    expect(line(state, 1).lineDiscountCents).toBe(198);
  });
});

describe("whole-sale discount and the customer default", () => {
  it("applies the whole-sale percent on the already reduced subtotal (scenario 7)", () => {
    const state = run([
      { ...add({ ...KERZE, sellingPrice: 100 }) },
      link(ERIKA),
      { type: "setDiscount", discount: { kind: "percent", percent: 5 } },
    ]);
    expect(basketTotals(state).totalCents).toBe(8550);
  });
});

describe("card payment lock", () => {
  it("ignores link, replace and remove while locked and accepts them again after unlock", () => {
    const locked = run([link(ERIKA), add(KERZE), { type: "lockCustomer", locked: true }]);
    expect(locked.customerLocked).toBe(true);
    expect(basketReducer(locked, link(MAX))).toBe(locked);
    expect(basketReducer(locked, unlink)).toBe(locked);
    const open = basketReducer(locked, { type: "lockCustomer", locked: false });
    expect(basketReducer(open, link(MAX)).customer).toEqual(MAX);
  });

  it("discard and finalized clear customer and lock", () => {
    const state = run([link(ERIKA), { type: "lockCustomer", locked: true }, { type: "discard" }]);
    expect(state).toEqual(initialBasket);
    expect(initialBasket.customer).toBeNull();
    expect(initialBasket.customerLocked).toBe(false);
  });
});
