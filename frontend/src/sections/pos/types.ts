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
