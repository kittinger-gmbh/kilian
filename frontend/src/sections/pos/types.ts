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
// Aliases of the generated schema (contract `RegisterOverview`, `DayFigures`, `RegisterTransaction`, `SaleLine`, `TaxTotal`).
// Money is signed: withdrawals, returns and cancellations are negative amounts, discounts positive (see `DayFigures`).

export type Money = Schemas["Money"];

export type TransactionKind = Schemas["TransactionKind"];

/** A link to another transaction of the register: a cancellation of a sale, or the sale it cancels. */
export type TransactionRef = Schemas["TransactionRef"];

/** One row of the register's transactions. */
export type RegisterTransaction = Schemas["RegisterTransaction"];

/** Tax totals per rate; `gross` is the amount of the rate, `net` and `tax` split it. */
export type TaxTotal = Schemas["TaxTotal"];

/** The account a line books on. */
export type AccountRef = Schemas["AccountRef"];

/** One line of a sale. */
export type SaleLine = Schemas["SaleLine"];

/** Figures of one business day, signed as the contract describes. */
export type DayFigures = Schemas["DayFigures"];

/** `GET /api/pos/registers/{id}/overview` (contract `RegisterOverview`). */
export type RegisterOverview = Schemas["RegisterOverview"];

// ---------------------------------------------------------------- day closing (US2)
// Narrow local types until T104 regenerates `api/schema.d.ts` with the closing schemas (contract `DayClosingInput`,
// `DayClosing`, `DayClosingPage` in `specs/010-pos-checkout/contracts/openapi.yaml`). Replace them with `Schemas[...]`
// aliases then.

/** `POST /api/pos/registers/{id}/closings` body: only the counted total and the last number the count was made for. */
export interface DayClosingInput {
  counted: number;
  expectedLastNumber: number;
}

/** A closed business day (contract `DayClosing`); `reopenedAt` is set once the closing was reopened. */
export interface DayClosing {
  id: string;
  date: string;
  counted: number;
  expected: number;
  lastNumber: number;
  figures: DayFigures;
  closedAt: string;
  closedBy: string;
  reopenedAt: string | null;
  reopenedBy: string | null;
}

/** `GET /api/pos/registers/{id}/closings` (newest first, 50 per page). */
export interface DayClosingPage {
  items: DayClosing[];
  page: number;
  totalCount: number;
}
