import type { LookupArticle } from "../stock/types";

// Narrow local types of the point-of-sale API (feature 010, specs/010-pos-checkout/contracts/openapi.yaml).
// TODO: replace these with aliases of the generated `api/schema.d.ts` once the 010 endpoints exist (`npm run api:generate`).

export type DayStatus = "none" | "open" | "closed" | "closingMissing";

export interface PosAccountRef {
  id: string;
  accountNumber: number;
  name: string;
  kind: "asset" | "proceeds";
  isActive: boolean;
}

/** One register as listed by `GET /api/registers` (only the fields the sales screens use). */
export interface Register {
  id: string;
  name: string;
  location: { id: string; name: string; isActive: boolean };
  account: PosAccountRef;
  etag: string;
  isActive: boolean;
  /** Gross euros. */
  balance: number;
  dayStatus: DayStatus;
  /** yyyy-MM-dd of the open or the missing day. */
  openDayDate: string | null;
  /** ISO date-time the open day was opened. */
  openedAt: string | null;
}

/** An article of the lookup: the 005 lookup answer plus the gross selling price (euros) the basket needs. */
export type PosArticle = LookupArticle & { sellingPrice: number };

/** `GET /api/articles/lookup` in `auto` mode, as the scan uses it. */
export interface LookupResult {
  kind: "ean" | "invalidEan" | "text";
  match?: PosArticle;
  matches?: PosArticle[];
  matchCount?: number;
}

export interface SaleLineInput {
  articleId: string;
  /** Decimal count, one decimal place; negative = return line. */
  count: number;
  unitPrice: number;
  lineDiscount?: number;
  ean?: string | null;
}

export interface SaleDiscountInput {
  kind: "amount" | "percent";
  value: number;
}

/** `POST /api/pos/registers/{id}/sales` body. */
export interface SaleInput {
  /** Client-generated (UUIDv7) when the payment step opens; reused on retry. */
  id: string;
  lines: SaleLineInput[];
  discount: SaleDiscountInput | null;
  paymentMethod: "cash";
  given: number | null;
}

/** The recorded sale as answered by the sale endpoint (201 or 200 for a repeat). */
export interface RegisterTransactionDetails {
  id: string;
  number: number;
  kind: "sale" | "cancellation" | "deposit" | "withdrawal";
  amount: number;
  balanceAfter?: number;
  register: { id: string; name: string };
  businessDay?: string;
  given?: number | null;
  change?: number | null;
}

/** A refusal (409) of a register rule, as the body carries it; the client keeps `code` only. */
export interface PosRefusal {
  code: string;
  date?: string;
  article?: { id: string; name: string };
  available?: number;
}
