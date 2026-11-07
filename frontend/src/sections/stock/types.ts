import type { components } from "../../api/schema";

/**
 * Shapes of the stockkeeping API, aliased from the generated `api/schema.d.ts` (no hand-written copies).
 */
export type StockLocation = components["schemas"]["StockLocation"];
export type StockLocationDetails = components["schemas"]["StockLocationDetails"];
export type MovementReason = components["schemas"]["MovementReason"];
export type MovementReasonDetails = components["schemas"]["MovementReasonDetails"];
export type FixedKind = components["schemas"]["FixedKind"];
export type LookupArticle = components["schemas"]["LookupArticle"];
export type ArticleLookupResult = components["schemas"]["ArticleLookupResult"];
export type MovementType = components["schemas"]["MovementType"];
export type MovementStatus = components["schemas"]["MovementStatus"];
export type MovementStamp = components["schemas"]["MovementStamp"];
export type MovementRef = components["schemas"]["MovementRef"];
export type ReasonRef = components["schemas"]["ReasonRef"];
export type VendorRef = components["schemas"]["VendorRef"];
export type LocationRef = components["schemas"]["LocationRef"];
export type LineArticle = components["schemas"]["LineArticle"];
export type LineCountResponse = components["schemas"]["LineCountResponse"];
export type InventoryRunRef = components["schemas"]["InventoryRunRef"];
/**
 * `inventoryRun` (feature 006): set on the booking of an inventory. The generated schema does not carry it on the
 * details and list items yet (T024 and the 005 list item change); the fields are optional until it does.
 */
export type StockMovement = components["schemas"]["StockMovement"] & {
  inventoryRun?: InventoryRunRef | null;
};
export type StockMovementLine = components["schemas"]["StockMovementLine"];
export type StockMovementCreate = components["schemas"]["StockMovementCreate"];
export type StockMovementDocument = components["schemas"]["StockMovementDocument"];
export type StockMovementListItem = components["schemas"]["StockMovementListItem"] & {
  /** The effective time of a booking (its Stichzeitpunkt); the list item's `date` is the same instant for a booking. */
  effectiveAt?: string | null;
  inventoryRun?: InventoryRunRef | null;
};
export type StockMovementList = components["schemas"]["StockMovementList"];
/** One line of a save body (`StockMovementDocument["lines"]`). */
export type StockMovementDocumentLine = StockMovementDocument["lines"][number];
export type MovementRefusal = components["schemas"]["MovementRefusal"];
