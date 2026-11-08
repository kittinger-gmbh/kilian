// Shapes of the inventory API, aliased from the generated api/schema.d.ts (specs/007-inventur/contracts/openapi.yaml). The generator
// types 32-bit and double numbers as `number | string`; the API sends JSON numbers, so the aliases narrow those fields (as the
// article types do).
import type { components } from "../../api/schema";

type Schemas = components["schemas"];

/** Replaces the generated types of the given fields (`number | string` for JSON numbers) by the narrowed ones. */
type Narrow<T, M> = Omit<T, keyof M> & M;

export type InventoryStatus = Schemas["InventoryStatus"];

/** `valuation`: the article's stored valuation ("Bewertung"); `buyingPrice`: EK netto. */
export type ValueBasis = Schemas["ValueBasis"];

/** Named "Inventur {Lagerort} zum {dd.MM.yyyy}". */
export type InventoryRunRef = Schemas["InventoryRunRef"];

/**
 * `closableFrom` is the first day the run can be closed (`yyyy-MM-dd`, the day after the Stichtag, shop time). Closing is decided by
 * this day, not by the browser's date.
 */
export type InventoryRun = Narrow<Schemas["InventoryRun"], { articleCount: number }>;

/** `hasEntries` locks location and date; `stichzeitpunkt` is `{inventoryDate}` 23:59:59.9999999 in the shop time zone. */
export type InventoryRunDetails = Narrow<Schemas["InventoryRunDetails"], { articleCount: number }>;

export type InventoryArticle = Narrow<
  Schemas["InventoryArticle"],
  {
    /** The stored valuation, `null` when none. */
    valuation: number | null;
    vendor: Narrow<Schemas["InventoryArticleVendor"], { calculationFactor: number }>;
  }
>;

export type InventoryEntryInput = Schemas["InventoryEntryInput"];

export type InventoryEntryCreate = Schemas["InventoryEntryCreate"];

/** `isValuationAdjusted` is shown as "angepasst". */
export type InventoryEntry = Schemas["InventoryEntry"];

export type InventoryEntrySaved = Narrow<Schemas["InventoryEntrySaved"], { revaluedCount: number }>;

export type InventoryEntryPage = Narrow<
  Schemas["InventoryEntryPage"],
  { page: number; pageSize: 25; pageCount: number; matchCount: number }
>;

export type EvaluationRow = Narrow<Schemas["EvaluationRow"], { calculationFactor: number }>;

export type EvaluationSummary = Narrow<Schemas["EvaluationSummary"], { articleCount: number }>;

export type InventoryEvaluation = Narrow<
  Schemas["InventoryEvaluation"],
  {
    rows: EvaluationRow[];
    page: number;
    pageSize: 50;
    pageCount: number;
    /** Rows after view and filters. */
    matchCount: number;
    /** All rows of the evaluation. */
    totalCount: number;
    summary: { shown: EvaluationSummary; all: EvaluationSummary };
    options: Narrow<Schemas["EvaluationOptionsResponse"], { calculationFactors: number[] }>;
  }
>;

export type RevaluationPreview = Narrow<
  Schemas["RevaluationPreview"],
  {
    items: Narrow<
      Schemas["RevaluationItemResponse"],
      { oldValuation: number; newValuation: number; entryCount: number }
    >[];
  }
>;

/** `articleCount`: articles with a difference other than 0; `valueChange`: Σ difference × unit value, signed. */
export type BookingPreview = Narrow<Schemas["BookingPreview"], { articleCount: number }>;

export type InventoryRefusal = Schemas["InventoryRefusal"];

export type InventoryRefusalCode = InventoryRefusal["code"];
