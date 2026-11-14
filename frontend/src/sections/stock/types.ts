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
/** Every movement type the list and the details show: the editor's types plus `sale` (feature 010, read-only). */
export type ListedMovementType = MovementType | "sale";
export type MovementStatus = components["schemas"]["MovementStatus"];
export type MovementStamp = components["schemas"]["MovementStamp"];
export type MovementRef = components["schemas"]["MovementRef"];
export type ReasonRef = components["schemas"]["ReasonRef"];
export type VendorRef = components["schemas"]["VendorRef"];
export type LocationRef = components["schemas"]["LocationRef"];
export type LineArticle = components["schemas"]["LineArticle"];
export type LineCountResponse = components["schemas"]["LineCountResponse"];
export type InventoryRunRef = components["schemas"]["InventoryRunRef"];
export type StockMovement = components["schemas"]["StockMovement"];
export type StockMovementLine = components["schemas"]["StockMovementLine"];
export type StockMovementCreate = components["schemas"]["StockMovementCreate"];
export type StockMovementDocument = components["schemas"]["StockMovementDocument"];
export type StockMovementListItem = components["schemas"]["StockMovementListItem"];
export type StockMovementList = components["schemas"]["StockMovementList"];
/** The register transaction of a sale movement (feature 010, `RegisterTransactionLink`); null for every other movement. */
export interface RegisterTransactionLink {
  registerId: string;
  registerName: string;
  transactionId: string;
  number: number;
  kind: "sale" | "cancellation";
}
/** The point-of-sale field of a movement (feature 010); until `schema.d.ts` carries it. */
export interface RegisterTransactionField {
  registerTransaction?: RegisterTransactionLink | null;
}
/** One line of a save body (`StockMovementDocument["lines"]`). */
export type StockMovementDocumentLine = StockMovementDocument["lines"][number];
export type MovementRefusal = components["schemas"]["MovementRefusal"];
