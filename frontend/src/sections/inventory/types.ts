// Replace with aliases of schema.d.ts once the inventory endpoints exist (T028).
// Shapes follow specs/006-inventur/contracts/openapi.yaml; field names and optionality are the contract's.
import type { components } from "../../api/schema";

type LocationRef = components["schemas"]["LocationRef"];
type VendorRef = components["schemas"]["VendorRef"];
type ChangeStamp = components["schemas"]["ChangeStamp"];
type MovementRef = components["schemas"]["MovementRef"];
type Quantity = components["schemas"]["Quantity"];

export type InventoryStatus = "open" | "closed" | "booked";

/** `valuation`: the article's stored valuation ("Bewertung"); `buyingPrice`: EK netto. */
export type ValueBasis = "valuation" | "buyingPrice";

/** Named "Inventur {Lagerort} zum {dd.MM.yyyy}". */
export interface InventoryRunRef {
  id: string;
  location: LocationRef;
  /** `yyyy-MM-dd` */
  inventoryDate: string;
}

export interface InventoryRun {
  id: string;
  location: LocationRef;
  /** `yyyy-MM-dd` */
  inventoryDate: string;
  status: InventoryStatus;
  /** Distinct counted articles. */
  articleCount: number;
  /** Σ quantity × valuation of the entries, euros. */
  inventoryValue: number;
  /**
   * The first day the run can be closed (`yyyy-MM-dd`, the day after the Stichtag, shop time). Closing is decided by
   * this day, not by the browser's date. Optional here because some answers and fixtures omit it; the server sends it.
   */
  closableFrom?: string;
  etag: string;
}

export interface InventoryRunDetails extends InventoryRun {
  /** `{inventoryDate}` 23:59:59.9999999 in the shop time zone. */
  stichzeitpunkt: string;
  cutoffPassed: boolean;
  /** The day after `inventoryDate` (the server's answer). */
  closableFrom: string;
  /** `true` locks location and date. */
  hasEntries: boolean;
  movement: MovementRef | null;
  created: ChangeStamp;
  lastChanged: ChangeStamp;
  booked: ChangeStamp | null;
}

export interface InventoryArticle {
  id: string;
  name: string;
  manufacturerNumber: string | null;
  vendor: {
    id: string;
    name: string;
    calculationFactor: number;
  };
  categoryDisplayName: string;
  buyingPrice: number;
  sellingPrice: number;
  /** The stored valuation, `null` when none. */
  valuation: number | null;
  defaultValuation: number;
  valueBasis: ValueBasis;
  isActive: boolean;
  /** Send as `articleEtag` with `rememberValuation`. */
  etag: string;
}

export interface InventoryEntryInput {
  quantity: Quantity;
  valuation: number;
  /** "Bewertung merken"; default `false`. */
  rememberValuation?: boolean;
  /** Required with `rememberValuation`. */
  articleEtag?: string;
}

export interface InventoryEntryCreate extends InventoryEntryInput {
  /** Created by the client. */
  id: string;
  articleId: string;
}

export interface InventoryEntry {
  id: string;
  article: {
    id: string;
    name: string;
    isActive: boolean;
  };
  vendor: VendorRef;
  buyingPrice: number;
  valuation: number;
  /** Shown as "angepasst". */
  isValuationAdjusted: boolean;
  quantity: Quantity;
  created: ChangeStamp;
  lastChanged: ChangeStamp;
  etag: string;
}

export interface InventoryEntrySaved extends InventoryEntry {
  /** Other entries in open runs that took the remembered valuation. */
  revaluedCount: number;
}

export interface InventoryEntryPage {
  items: InventoryEntry[];
  page: number;
  pageSize: 25;
  pageCount: number;
  /** All entries of the run. */
  matchCount: number;
}

export interface EvaluationRow {
  article: {
    id: string;
    name: string;
    manufacturerNumber: string | null;
    /** `true` for frozen rows. */
    isActive: boolean;
  };
  vendor: {
    /** `null` for frozen rows. */
    id?: string | null;
    name: string;
  };
  calculationFactor: number;
  unitValue: number;
  valueBasis: ValueBasis;
  /** "Bestand" (booked: "Bestand alt"). */
  stock: Quantity;
  /** "Gezählt" (booked: "Bestand neu"). */
  counted: Quantity;
  /** counted − stock (booked: the applied correction). */
  difference: Quantity;
  countedValue: number;
}

export interface EvaluationSummary {
  articleCount: number;
  countedValue: number;
  stockValue: number;
  differenceValue: number;
}

export interface InventoryEvaluation {
  rows: EvaluationRow[];
  page: number;
  pageSize: 50;
  pageCount: number;
  /** Rows after view and filters. */
  matchCount: number;
  /** All rows of the evaluation. */
  totalCount: number;
  /** The moment the stock refers to. */
  stockAt: string;
  /** `true` while the Stichzeitpunkt has not been reached. */
  stockIsCurrent: boolean;
  /** `true` for booked runs. */
  frozen: boolean;
  summary: {
    shown: EvaluationSummary;
    all: EvaluationSummary;
  };
  options: {
    vendors: { id: string; name: string }[];
    calculationFactors: number[];
  };
}

export interface RevaluationPreview {
  items: {
    article: { id: string; name: string };
    oldValuation: number;
    newValuation: number;
    /** At least 1. */
    entryCount: number;
  }[];
}

export interface BookingPreview {
  /** Articles with a difference other than 0. */
  articleCount: number;
  /** Σ difference × unit value, signed. */
  valueChange: number;
  /** Articles whose stock at the location would go below 0 after the Stichzeitpunkt. */
  negativeStock: {
    article: { id: string; name: string };
    lowestStock: Quantity;
  }[];
}

export type InventoryRefusalCode =
  | "runExists"
  | "dateNotAfterBooked"
  | "locked"
  | "booked"
  | "hasEntries"
  | "notOpen"
  | "notClosed"
  | "tooEarly"
  | "bookingChanged"
  | "noArticle"
  | "invalidEan";

export interface InventoryRefusal {
  type?: string | null;
  title?: string | null;
  status?: number | string | null;
  detail?: string | null;
  instance?: string | null;
  traceId?: string;
  code: InventoryRefusalCode;
  /** `runExists`. */
  run?: InventoryRunRef;
  /** `dateNotAfterBooked`. */
  lastBookedDate?: string;
  /** `locked`. */
  fields?: ("locationId" | "inventoryDate")[];
  /** `hasEntries`. */
  count?: number;
  /** `tooEarly`. */
  closableFrom?: string;
  /** `bookingChanged`. */
  preview?: BookingPreview;
  /** `noArticle`: the normalised EAN. */
  ean?: string;
  /** `invalidEan`: the input as sent. */
  input?: string;
}
