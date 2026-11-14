// STUB (T070, Sonnet): the types and the public surface are final; the behaviour is implemented by T070.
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

/** STUB: returns the state unchanged until T070 implements the rules. */
export function basketReducer(state: BasketState, action: BasketAction): BasketState {
  void action;
  return state;
}

/** STUB: zero totals until T070 implements them with posMath. */
export function basketTotals(state: BasketState): BasketTotals {
  void state;
  return {
    subtotalCents: 0,
    lineDiscountsCents: 0,
    transactionDiscountCents: 0,
    totalCents: 0,
  };
}
