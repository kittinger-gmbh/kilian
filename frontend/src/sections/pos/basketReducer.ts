import type { SaleInput } from "./types";
import { lineAmountCents, lineTotalCents, percentDiscountCents } from "./posMath";

// Counts are integers in tenths (decimal(5,1)), money integers in cents (research R7, posMath.ts).

export interface BasketArticle {
  id: string;
  name: string;
  ean: string | null;
  /** Gross euros, as the article carries it. The line freezes it in cents when the article is added. */
  sellingPrice: number;
}

export interface BasketLine {
  id: string;
  articleId: string;
  name: string;
  ean: string | null;
  unitPriceCents: number;
  countTenths: number;
  /** Positive amount in cents; null-free, 0 means no line discount. */
  lineDiscountCents: number;
}

export type TransactionDiscount =
  { kind: "amount"; cents: number } | { kind: "percent"; percent: number };

export interface BasketState {
  lines: BasketLine[];
  discount: TransactionDiscount | null;
}

export type BasketAction =
  /** A scan or a search pick: a new line with count 1 at the article's price, or the existing line raised by 1. */
  | { type: "add"; lineId: string; article: BasketArticle }
  /** Direct count entry as typed: comma or point, one decimal, −999,9 … 999,9, zero refused. */
  | { type: "setCount"; lineId: string; text: string }
  /** The "−" and "+" buttons: one whole unit; 0 is skipped. */
  | { type: "step"; lineId: string; delta: 1 | -1 }
  /** Line discount in cents; null removes it. Refused when not above 0 or above the line amount. */
  | { type: "setLineDiscount"; lineId: string; cents: number | null }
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

export const initialBasket: BasketState = { lines: [], discount: null };

const MAX_TENTHS = 9999;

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

/** A line discount larger than the (new) line amount is cut down to it. */
function clampDiscount(line: BasketLine): BasketLine {
  const limit = Math.abs(lineAmount(line));
  return line.lineDiscountCents > limit ? { ...line, lineDiscountCents: limit } : line;
}

function withCount(state: BasketState, lineId: string, countTenths: number): BasketState {
  if (Math.abs(countTenths) > MAX_TENTHS) {
    return state;
  }
  const lines = state.lines.map((line) =>
    line.id === lineId ? clampDiscount({ ...line, countTenths }) : line,
  );
  return normalize({ lines, discount: state.discount });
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
      const existing = state.lines.find((line) => line.articleId === action.article.id);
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
      };
      return { ...state, lines: [...state.lines, line] };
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
      if (
        cents !== null &&
        (!Number.isInteger(cents) || cents <= 0 || cents > Math.abs(lineAmount(line)))
      ) {
        return state;
      }
      return normalize({
        ...state,
        lines: state.lines.map((item) =>
          item.id === line.id ? { ...item, lineDiscountCents: cents ?? 0 } : item,
        ),
      });
    }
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
  sale: SaleInput,
  names: ReadonlyMap<string, string>,
  fallbackName: string,
  makeId: () => string,
): BasketState {
  const lines = sale.lines.map<BasketLine>((line) => ({
    id: makeId(),
    articleId: line.articleId,
    name: names.get(line.articleId) ?? fallbackName,
    ean: line.ean ?? null,
    unitPriceCents: Math.round(Number(line.unitPrice) * 100),
    countTenths: Math.round(Number(line.count) * 10),
    lineDiscountCents: Math.round(Number(line.lineDiscount ?? 0) * 100),
  }));
  const discount: TransactionDiscount | null = sale.discount
    ? sale.discount.kind === "amount"
      ? { kind: "amount", cents: Math.round(Number(sale.discount.value) * 100) }
      : { kind: "percent", percent: Number(sale.discount.value) }
    : null;
  return { lines, discount };
}

/** Line total in cents (line discount applied) of one line. */
export function lineTotalOf(line: BasketLine): number {
  return lineTotalCents(line.countTenths, line.unitPriceCents, line.lineDiscountCents);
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
