import type { components } from "../../api/schema";

// Point-of-sale API shapes (feature 010): aliases of the generated `api/schema.d.ts`, no hand-written copies.
type Schemas = components["schemas"];

export type DayStatus = Schemas["DayStatus"];

/** One register as listed by `GET /api/registers`. */
export type Register = Schemas["Register"];

/** An article of the lookup; `sellingPrice` is the gross price in euros (null when none). */
export type PosArticle = Schemas["LookupArticle"];

/** `GET /api/articles/lookup` in `auto` mode, as the scan uses it. */
export type LookupResult = Schemas["ArticleLookupResult"];

/** `POST /api/pos/registers/{id}/sales` body. Client-generated `id` (UUIDv7) when the payment step opens; reused on retry. */
export type SaleInput = Schemas["SaleInput"];

export type SaleLineInput = NonNullable<SaleInput["lines"]>[number];

export type SaleDiscountInput = Schemas["DiscountInput"];

/** The recorded sale as answered by the sale endpoint (201 or 200 for a repeat). */
export type RegisterTransactionDetails = Schemas["RegisterTransactionDetails"];

/** A 409 refusal of a register rule (contract `PosRefusal`); the client reads `code` and the members it shows. */
export type PosRefusal = Schemas["PosRefusal"];

// ---------------------------------------------------------------- overview and transaction details (US3)
// Narrow local shapes of `contracts/openapi.yaml` (`RegisterOverview`, `DayFigures`, `RegisterTransaction`,
// `RegisterTransactionDetails`, `SaleLine`, `TaxTotal`). The generated schema does not carry them yet.
// TODO(T088): replace these with generated aliases of `api/schema.d.ts` once the backend has regenerated it.

/** Money in euros, at most two decimals (contract `Money`). */
export type Money = number;

export type TransactionKind = "sale" | "cancellation" | "deposit" | "withdrawal";

/** A link to another transaction of the register: a cancellation of a sale, or the sale it cancels. */
export interface TransactionRef {
  id: string;
  number: number;
}

/** One row of the register's transactions (contract `RegisterTransaction`). */
export interface RegisterTransaction {
  id: string;
  number: number;
  kind: TransactionKind;
  recordedAt: string;
  recordedBy: string;
  amount: Money;
  balanceAfter: Money;
  reason: string | null;
  lineCount: number | null;
  cancelledBy: TransactionRef | null;
  cancels: TransactionRef | null;
}

/** Tax totals per rate (contract `TaxTotal`); `gross` is the amount of the rate, `net` and `tax` split it. */
export interface TaxTotal {
  taxRate: number;
  gross: Money;
  net: Money;
  tax: Money;
}

/** The account a line books on (contract `AccountRef`). */
export interface AccountRef {
  id: string;
  accountNumber: number;
  name: string;
  kind: "asset" | "proceeds";
  isActive: boolean;
}

/** One line of a sale (contract `SaleLine`). */
export interface SaleLine {
  position: number;
  articleId: string;
  articleName: string;
  ean: string | null;
  count: number;
  unitPrice: Money;
  lineDiscount: Money;
  distributedDiscount: Money;
  lineTotal: Money;
  taxRate: number;
  account: AccountRef;
}

/** Figures of one business day (contract `DayFigures`). */
export interface DayFigures {
  openingBalance: Money;
  salesCount: number;
  grossTurnover: Money;
  returnsTotal: Money;
  cancellationsCount: number;
  cancellationsTotal: Money;
  discountsTotal: Money;
  taxTotals: TaxTotal[];
  deposits: Money;
  withdrawals: Money;
  expectedBalance: Money;
  /** Sent as `expectedLastNumber` when the day is closed. */
  lastNumber: number;
}

/** `GET /api/pos/registers/{id}/overview` (contract `RegisterOverview`). */
export interface RegisterOverview {
  register: Register;
  balance: Money;
  dayStatus: DayStatus;
  day: {
    date: string;
    status: "open" | "closed";
    figures: DayFigures;
    closingId: string | null;
    canReopen: boolean;
  } | null;
  transactions: RegisterTransaction[];
  page: number;
  totalCount: number;
}

/** `GET /api/pos/registers/{id}/transactions/{transactionId}` (contract `RegisterTransactionDetails`). */
export interface TransactionDetails extends RegisterTransaction {
  register: { id: string; name: string };
  businessDay: string;
  lines?: SaleLine[];
  subtotal?: Money | null;
  discount?: { kind: "amount" | "percent"; value: number; amount: Money } | null;
  total?: Money | null;
  taxTotals?: TaxTotal[];
  paymentMethod?: "cash" | null;
  given?: Money | null;
  change?: Money | null;
  turnoverAfter?: number | null;
  stockMovementId?: string | null;
}
