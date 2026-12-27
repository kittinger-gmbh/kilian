import type {
  CustomerSnapshot,
  LineDiscountSource,
  SaleInputWithCustomer,
  SaleLineCustomerInput,
} from "./types";
import {
  lineAmountCents,
  lineTotalCents,
  percentDiscountCents,
  percentLineDiscountCents,
} from "./posMath";

export type { CustomerSnapshot, LineDiscountSource } from "./types";

// Counts are integers in tenths (decimal(5,1)), money integers in cents (research R7, posMath.ts).

export interface BasketArticle {
  id: string;
  name: string;
  ean: string | null;
  /** Gross euros, as the article carries it. The line freezes it in cents when the article is added. */
  sellingPrice: number;
  /** False for an article in a category without customer discount (FR-026); absent means eligible. Kept on the line. */
  customerDiscountEligible?: boolean;
  /** A commission article (feature 017): it has one line per unit price instead of one line. */
  isCommission?: boolean;
  /** The cashier typed `sellingPrice` in the price dialog; only such a price can be corrected. */
  priceEntered?: boolean;
}

/**
 * The discount of a line as the cashier or the customer level set it. An amount is always entered and stays the amount on
 * a count change; a percent keeps its percent and is recomputed in cents (`lineDiscountCents`).
 */
export type LineDiscount =
  | { kind: "amount"; cents: number; source: "entered" }
  | { kind: "percent"; percent: number; source: LineDiscountSource };

/** A discount the cashier types for a line (€ or %). */
export type EnteredLineDiscount =
  { kind: "amount"; cents: number } | { kind: "percent"; percent: number };

export interface BasketLine {
  id: string;
  articleId: string;
  name: string;
  ean: string | null;
  unitPriceCents: number;
  countTenths: number;
  /** Positive amount in cents; null-free, 0 means no line discount. Always derived from `discount` by the reducer. */
  lineDiscountCents: number;
  /** Amount or percent with its source; null means no line discount. */
  discount?: LineDiscount | null;
  /** From the article when the line was added; an ineligible line gets no customer default. */
  customerDiscountEligible?: boolean;
  /** The cashier removed the discount of this line: no customer default is applied again until a new one is entered. */
  discountRemoved?: boolean;
  /** A commission article (feature 017); a restored line knows it only for an entered price. */
  isCommission?: boolean;
  /** The unit price was typed by the cashier and can be corrected until payment starts (FR-030). */
  priceEntered?: boolean;
}

export type TransactionDiscount =
  { kind: "amount"; cents: number } | { kind: "percent"; percent: number };

export interface BasketState {
  lines: BasketLine[];
  discount: TransactionDiscount | null;
  /** The linked customer (snapshot taken at linking), null without one. */
  customer?: CustomerSnapshot | null;
  /** True while a card payment runs: the customer cannot be linked, replaced or removed (FR-027). */
  customerLocked?: boolean;
}

export type BasketAction =
  /** A scan or a pick: a new line with count 1 at the article's price, or the `matchingLine` raised by 1. */
  | { type: "add"; lineId: string; article: BasketArticle }
  /** Corrects an entered price; refused for other lines, out of range and below a euro line discount (FR-030, FR-031). */
  | { type: "setUnitPrice"; lineId: string; cents: number }
  /** Direct count entry as typed: comma or point, one decimal, −999,9 … 999,9, zero refused. */
  | { type: "setCount"; lineId: string; text: string }
  /** The "−" and "+" buttons: one whole unit; 0 is skipped. */
  | { type: "step"; lineId: string; delta: 1 | -1 }
  /** Line discount in cents; null removes it. Refused when not above 0 or above the line amount. */
  | { type: "setLineDiscount"; lineId: string; cents: number | null }
  /** Entered line discount (€ or %); null, an amount of 0 or a percent of 0 removes it and keeps the customer default off. */
  | { type: "enterLineDiscount"; lineId: string; discount: EnteredLineDiscount | null }
  /** Links a customer, or replaces the linked one (the defaults take the new percent); ignored while locked. */
  | { type: "setCustomer"; customer: CustomerSnapshot }
  /** Removes the customer and the customer defaults, entered discounts stay; ignored while locked. */
  | { type: "removeCustomer" }
  /** The name of the linked customer, read after a restore (the stored sale carries none); ignored unless the id still matches. */
  | { type: "setCustomerName"; customerId: string; name: string }
  /** Locks or unlocks the customer for a card payment. */
  | { type: "lockCustomer"; locked: boolean }
  | { type: "remove"; lineId: string }
  /** Transaction discount; refused while the basket has return lines. */
  | { type: "setDiscount"; discount: TransactionDiscount | null }
  /** Replaces the basket, for the basket of a card payment that is read back from the server (`basketFromSale`). */
  | { type: "restore"; state: BasketState }
  | { type: "discard" }
  | { type: "finalized" };

export interface BasketTotals {
  /** Sum of the line totals (line discounts applied), cents. */
  subtotalCents: number;
  /** Sum of the line discounts, cents. */
  lineDiscountsCents: number;
  /** The transaction discount in cents (0 without one). */
  transactionDiscountCents: number;
  /** Subtotal minus the transaction discount, cents. */
  totalCents: number;
}

export const initialBasket: BasketState = {
  lines: [],
  discount: null,
  customer: null,
  customerLocked: false,
};

const MAX_TENTHS = 9999;

/** Largest unit price the till takes, 99.999,99 € (FR-027). */
export const MAX_UNIT_PRICE_CENTS = 9_999_999;

/**
 * The line an added article raises (FR-029): for a commission article the first one with the same article and unit price,
 * for every other article the line of the article.
 */
export function matchingLine(
  lines: BasketLine[],
  article: Pick<BasketArticle, "id" | "sellingPrice" | "isCommission">,
): BasketLine | undefined {
  const cents = Math.round(article.sellingPrice * 100);
  return lines.find(
    (line) =>
      line.articleId === article.id && (!article.isCommission || line.unitPriceCents === cents),
  );
}

/** Whether the euro discount of a line would exceed the line amount at this unit price (FR-031). */
export function isPriceBelowDiscount(line: BasketLine, cents: number): boolean {
  return (
    line.discount?.kind === "amount" &&
    Math.abs(lineAmountCents(line.countTenths, cents)) < line.lineDiscountCents
  );
}

/** One whole unit up or down from `countTenths`; 0 is skipped (1 − 1 → −1, −1 + 1 → 1). */
export function stepCount(countTenths: number, delta: 1 | -1): number {
  const next = countTenths + delta * 10;
  return next === 0 ? delta * 10 : next;
}

/** The count in tenths of a typed text, or null when it is no valid count (comma or point, one decimal, not 0, ±999,9). */
export function parseCountTenths(text: string): number | null {
  const match = /^(-?)(\d{1,3})(?:[.,](\d))?$/.exec(text.trim());
  if (!match) {
    return null;
  }
  const tenths = Number(match[2]) * 10 + Number(match[3] ?? 0);
  if (tenths === 0 || tenths > MAX_TENTHS) {
    return null;
  }
  return match[1] === "-" ? -tenths : tenths;
}

function lineAmount(line: BasketLine): number {
  return lineAmountCents(line.countTenths, line.unitPriceCents);
}

/**
 * The discount of a line for the current customer: an entered discount stays (an amount is cut down to the line amount, a
 * percent is recomputed); otherwise the customer default applies to an eligible line that was not stripped of its discount.
 */
function applyDiscount(line: BasketLine, customer: CustomerSnapshot | null): BasketLine {
  let discount = line.discount ?? null;
  if (discount === null || discount.source === "customer") {
    discount =
      customer !== null &&
      customer.discountPercent > 0 &&
      (line.customerDiscountEligible ?? true) &&
      !line.discountRemoved
        ? { kind: "percent", percent: customer.discountPercent, source: "customer" }
        : null;
  }
  let lineDiscountCents = 0;
  if (discount?.kind === "amount") {
    lineDiscountCents = Math.min(discount.cents, Math.abs(lineAmount(line)));
  } else if (discount?.kind === "percent") {
    lineDiscountCents = percentLineDiscountCents(
      line.countTenths,
      line.unitPriceCents,
      discount.percent,
    );
  }
  return { ...line, discount, lineDiscountCents };
}

function applyAll(state: BasketState): BasketState {
  return {
    ...state,
    lines: state.lines.map((line) => applyDiscount(line, state.customer ?? null)),
  };
}

function isValidEntered(discount: EnteredLineDiscount, line: BasketLine): boolean {
  if (discount.kind === "amount") {
    return (
      Number.isInteger(discount.cents) &&
      discount.cents > 0 &&
      discount.cents <= Math.abs(lineAmount(line))
    );
  }
  const { percent } = discount;
  return (
    Number.isFinite(percent) &&
    percent > 0 &&
    percent <= 100 &&
    Math.abs(percent * 100 - Math.round(percent * 100)) < 1e-9
  );
}

/** Sets or removes the entered discount of one line; null on invalid input. 0 (or null) is the explicit removal (FR-027a). */
function withEnteredDiscount(
  state: BasketState,
  lineId: string,
  discount: EnteredLineDiscount | null,
): BasketState | null {
  const line = state.lines.find((item) => item.id === lineId);
  if (!line) {
    return null;
  }
  const isZero =
    discount === null ||
    (discount.kind === "amount" ? discount.cents === 0 : discount.percent === 0);
  let next: BasketLine;
  if (isZero) {
    next = {
      ...line,
      discount: null,
      discountRemoved:
        (line.discount ?? null) !== null ||
        (state.customer ?? null) !== null ||
        (line.discountRemoved ?? false),
    };
  } else if (isValidEntered(discount, line)) {
    next = {
      ...line,
      discount: { ...discount, source: "entered" } as LineDiscount,
      discountRemoved: false,
    };
  } else {
    return null;
  }
  return normalize({
    ...state,
    lines: state.lines.map((item) =>
      item.id === lineId ? applyDiscount(next, state.customer ?? null) : item,
    ),
  });
}

function withCount(state: BasketState, lineId: string, countTenths: number): BasketState {
  if (Math.abs(countTenths) > MAX_TENTHS) {
    return state;
  }
  const lines = state.lines.map((line) =>
    line.id === lineId ? applyDiscount({ ...line, countTenths }, state.customer ?? null) : line,
  );
  return normalize({ ...state, lines });
}

/** Whether a transaction discount is valid for these lines: no return line, amount within the subtotal, percent 0 to 100 (FR-020). */
export function isValidDiscount(lines: BasketLine[], discount: TransactionDiscount): boolean {
  if (lines.some((line) => line.countTenths < 0)) {
    return false;
  }
  if (discount.kind === "amount") {
    const subtotal = lines.reduce((sum, line) => sum + lineTotalOf(line), 0);
    return Number.isInteger(discount.cents) && discount.cents > 0 && discount.cents <= subtotal;
  }
  const { percent } = discount;
  return (
    Number.isFinite(percent) &&
    percent > 0 &&
    percent <= 100 &&
    Math.abs(percent * 100 - Math.round(percent * 100)) < 1e-9
  );
}

/** Drops a transaction discount that no longer fits the lines (a return line, an amount above the subtotal). */
function normalize(state: BasketState): BasketState {
  return state.discount && !isValidDiscount(state.lines, state.discount)
    ? { ...state, discount: null }
    : state;
}

export function basketReducer(state: BasketState, action: BasketAction): BasketState {
  switch (action.type) {
    case "add": {
      const existing = matchingLine(state.lines, action.article);
      if (existing) {
        return withCount(state, existing.id, stepCount(existing.countTenths, 1));
      }
      const line: BasketLine = {
        id: action.lineId,
        articleId: action.article.id,
        name: action.article.name,
        ean: action.article.ean,
        unitPriceCents: Math.round(action.article.sellingPrice * 100),
        countTenths: 10,
        lineDiscountCents: 0,
        discount: null,
        customerDiscountEligible: action.article.customerDiscountEligible ?? true,
        discountRemoved: false,
        isCommission: action.article.isCommission ?? false,
        priceEntered: action.article.priceEntered ?? false,
      };
      return normalize({
        ...state,
        lines: [...state.lines, applyDiscount(line, state.customer ?? null)],
      });
    }
    case "setUnitPrice": {
      const { lineId, cents } = action;
      const line = state.lines.find((item) => item.id === lineId);
      if (
        !line?.priceEntered ||
        !Number.isInteger(cents) ||
        cents < 1 ||
        cents > MAX_UNIT_PRICE_CENTS ||
        isPriceBelowDiscount(line, cents)
      ) {
        return state;
      }
      return normalize({
        ...state,
        lines: state.lines.map((item) =>
          item.id === lineId
            ? applyDiscount({ ...item, unitPriceCents: cents }, state.customer ?? null)
            : item,
        ),
      });
    }
    case "setCount": {
      const tenths = parseCountTenths(action.text);
      return tenths === null ? state : withCount(state, action.lineId, tenths);
    }
    case "step": {
      const line = state.lines.find((item) => item.id === action.lineId);
      return line ? withCount(state, line.id, stepCount(line.countTenths, action.delta)) : state;
    }
    case "setLineDiscount": {
      const line = state.lines.find((item) => item.id === action.lineId);
      if (!line) {
        return state;
      }
      const cents = action.cents;
      if (cents !== null && !isValidEntered({ kind: "amount", cents }, line)) {
        return state;
      }
      return (
        withEnteredDiscount(state, line.id, cents === null ? null : { kind: "amount", cents }) ??
        state
      );
    }
    case "enterLineDiscount":
      return withEnteredDiscount(state, action.lineId, action.discount) ?? state;
    case "setCustomer":
      return (state.customerLocked ?? false)
        ? state
        : applyAll({ ...state, customer: action.customer });
    case "removeCustomer":
      return (state.customerLocked ?? false) || (state.customer ?? null) === null
        ? state
        : applyAll({ ...state, customer: null });
    case "setCustomerName":
      return state.customer?.id === action.customerId && state.customer.displayName !== action.name
        ? { ...state, customer: { ...state.customer, displayName: action.name } }
        : state;
    case "lockCustomer":
      return (state.customerLocked ?? false) === action.locked
        ? state
        : { ...state, customerLocked: action.locked };
    case "remove":
      return normalize({
        ...state,
        lines: state.lines.filter((line) => line.id !== action.lineId),
      });
    case "setDiscount":
      if (action.discount !== null && !isValidDiscount(state.lines, action.discount)) {
        return state;
      }
      return { ...state, discount: action.discount };
    case "restore":
      return action.state;
    case "discard":
    case "finalized":
      return initialBasket;
  }
}

/**
 * The basket of a stored sale request (a card payment's `sale`, research R5): counts in tenths, prices in cents. The request
 * carries no names, so `names` maps article ids to them; an article without a name gets `fallbackName`.
 */
export function basketFromSale(
  sale: SaleInputWithCustomer,
  names: ReadonlyMap<string, string>,
  fallbackName: string,
  makeId: () => string,
): BasketState {
  const customer: CustomerSnapshot | null = sale.customer
    ? {
        id: sale.customer.id,
        // The request carries no name; the page that restores the basket fills it from the customer lookup.
        displayName: names.get(sale.customer.id) ?? fallbackName,
        discountLevelName: sale.customer.discountLevelName,
        discountPercent: Number(sale.customer.discountPercent),
      }
    : null;
  const lines = sale.lines.map<BasketLine>((input) => {
    const line = input as typeof input & SaleLineCustomerInput;
    const percent = Number(line.lineDiscountPercent ?? 0);
    const amountCents = Math.round(Number(line.lineDiscount ?? 0) * 100);
    const source = line.lineDiscountSource ?? "entered";
    let discount: LineDiscount | null = null;
    if (percent > 0) {
      discount = { kind: "percent", percent, source };
    } else if (amountCents > 0) {
      discount = { kind: "amount", cents: amountCents, source: "entered" };
    }
    return applyDiscount(
      {
        id: makeId(),
        articleId: line.articleId,
        name: names.get(line.articleId) ?? fallbackName,
        ean: line.ean ?? null,
        unitPriceCents: Math.round(Number(line.unitPrice) * 100),
        countTenths: Math.round(Number(line.count) * 10),
        lineDiscountCents: amountCents,
        discount,
        customerDiscountEligible: line.customerDiscountEligible ?? true,
        // "entered" without an amount or percent is the explicit removal (contract SaleLineInputCustomerFields).
        discountRemoved: discount === null && source === "entered" && customer !== null,
        // Only a commission article can carry an entered price.
        isCommission: line.priceEntered === true,
        priceEntered: line.priceEntered === true,
      },
      customer,
    );
  });
  const discount: TransactionDiscount | null = sale.discount
    ? sale.discount.kind === "amount"
      ? { kind: "amount", cents: Math.round(Number(sale.discount.value) * 100) }
      : { kind: "percent", percent: Number(sale.discount.value) }
    : null;
  return { lines, discount, customer, customerLocked: false };
}

/** Line total in cents (line discount applied) of one line. */
export function lineTotalOf(line: BasketLine): number {
  return lineTotalCents(line.countTenths, line.unitPriceCents, line.lineDiscountCents);
}

/** Of the line discounts the sum of the customer defaults in cents ("davon Kundenrabatt"). */
export function customerDiscountCents(state: BasketState): number {
  return state.lines.reduce(
    (sum, line) => (line.discount?.source === "customer" ? sum + line.lineDiscountCents : sum),
    0,
  );
}

export function basketTotals(state: BasketState): BasketTotals {
  const subtotalCents = state.lines.reduce((sum, line) => sum + lineTotalOf(line), 0);
  const lineDiscountsCents = state.lines.reduce((sum, line) => sum + line.lineDiscountCents, 0);
  let transactionDiscountCents = 0;
  if (state.discount?.kind === "amount") {
    transactionDiscountCents = state.discount.cents;
  } else if (state.discount?.kind === "percent") {
    transactionDiscountCents = percentDiscountCents(subtotalCents, state.discount.percent);
  }
  transactionDiscountCents = Math.min(
    Math.max(transactionDiscountCents, 0),
    Math.max(subtotalCents, 0),
  );
  return {
    subtotalCents,
    lineDiscountsCents,
    transactionDiscountCents,
    totalCents: subtotalCents - transactionDiscountCents,
  };
}
