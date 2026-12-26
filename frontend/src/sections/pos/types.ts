import type { components, paths } from "../../api/schema";

// Point-of-sale API shapes (feature 010): aliases of the generated `api/schema.d.ts`, no hand-written copies.
type Schemas = components["schemas"];

export type DayStatus = Schemas["DayStatus"];

/** One register as listed by `GET /api/registers`. */
export type Register = Schemas["Register"];

/** A subcategory of "Kommissionsware" with its articles (`GET /api/pos/commission-articles`, feature 017). */
export type CommissionGroup = Schemas["CommissionGroup"];

export type CommissionArticle = Schemas["CommissionArticle"];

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

/** `POST /api/pos/registers/{id}/closings` body: only the counted total and the last number the count was made for. */
export type DayClosingInput = Schemas["DayClosingInput"];

/** A closed business day (contract `DayClosing`); `reopenedAt` is set once the closing was reopened, `canReopen` is the server's decision. */
export type DayClosing = Schemas["DayClosing"];

/** `GET /api/pos/registers/{id}/closings` (newest first, 50 per page). */
export type DayClosingPage = Schemas["DayClosingPage"];

// ---------------------------------------------------------------- cash movements and cancellation (US5, US7)
// Aliases of the generated schema: `CashMovementInput` (contract `recordCashMovement`); the cancellation body (`cancelSale`)
// has no named schema, so it is taken from the operation's request body.

/** `POST /api/pos/registers/{id}/cash-movements` body: a deposit or a withdrawal, the amount positive. */
export type CashMovementInput = Schemas["CashMovementInput"];

/** `POST /api/pos/registers/{id}/transactions/{transactionId}/cancel` body: the client-generated id of the cancellation. */
export type CancelSaleInput =
  paths["/api/pos/registers/{id}/transactions/{transactionId}/cancel"]["post"]["requestBody"]["content"]["application/json"];

// ---------------------------------------------------------------- card payments (feature 013)

/** A card payment of a register: the pending sale lives on the server while it is active (research R5). */
export type CardPayment = Schemas["CardPayment"];

export type CardPaymentStatus = Schemas["CardPaymentStatus"];

/** `POST /api/pos/registers/{id}/card-payment` body: the sale of 010 plus the cash part (0 for a pure card sale). */
export type CardPaymentStart = Schemas["CardPaymentStart"];

/** The register's terminal and what it can do right now (`GET …/card-terminal`, research R8). */
export type CardTerminalSummary = Schemas["CardTerminalSummary"];

export type CardTerminalStatus = Schemas["CardTerminalStatus"];

// ---------------------------------------------------------------- receipts (feature 012)

/** The state of one receipt print (`GET …/receipt-prints/{printId}`, the answer of `printReceipt`). */
export type ReceiptPrintResult = Schemas["ReceiptPrintResult"];

/** The outcome of a print that is no receipt (the day report): `outcome` and the reason of a failure. */
export type PrintOutcome = Schemas["PrintOutcome"];

/** The automatic print of a just-recorded transaction. */
export type ReceiptPrintRef = Schemas["ReceiptPrintRef"];

/** The fiscal data of a transaction (receipt number, Kassen-ID, signature status). */
export type TransactionFiscal = Schemas["TransactionFiscal"];

/** The print status of a transaction (status and copies). */
export type ReceiptPrintSummary = Schemas["ReceiptPrintSummary"];

/** A card payment with the `ETag` of the answer; the ETag guards abort and resolve (US2). */
export interface CardPaymentAnswer {
  payment: CardPayment;
  etag: string | null;
}

// ---------------------------------------------------------------- customer at the till (feature 015)

/** Where a line discount comes from (contract `LineDiscountSource`): the customer's level default or the cashier. */
export type LineDiscountSource = "entered" | "customer";

/** The snapshot the till takes when a customer is linked (contract `SaleCustomerInput`); the level can change meanwhile. */
export interface CustomerSnapshot {
  id: string;
  displayName: string;
  discountLevelName: string | null;
  discountPercent: number;
}

/** The 015 additions of `SaleLineInput` (contract `SaleLineInputCustomerFields`), until the generated schema carries them. */
export interface SaleLineCustomerInput {
  lineDiscountPercent?: number | string | null;
  lineDiscountSource?: LineDiscountSource;
  customerDiscountEligible?: boolean;
}

/** `SaleInput` with the 015 customer snapshot: the generated schema carries `customer` (`SaleCustomerInput`). */
export type SaleInputWithCustomer = SaleInput;

/** The slim customer the till receives (contract `TillCustomer`): never email, phone or street. */
export interface TillCustomer {
  id: string;
  displayName: string;
  plz: string | null;
  place: string | null;
  cardNumber: string;
  discountLevel: { id: string; name: string; percent: number } | null;
}

/**
 * The answer of `POST /api/customers/card-lookup` as the till uses it: 200 is `customer`, 404 `unknownCard` is `unknown`,
 * 409 `customerInactive` is `inactive` with the name from the refusal body.
 */
export type CardLookupResult =
  | { kind: "customer"; customer: TillCustomer }
  | { kind: "unknown" }
  | { kind: "inactive"; displayName: string };
