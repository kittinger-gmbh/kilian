import type { components } from "../../api/schema";

/**
 * Shapes of the stockkeeping API, aliased from the generated `api/schema.d.ts` (no hand-written copies).
 * Movement shapes (StockMovement, StockMovementLine, …) are added here when the stories that use them generate them.
 */
export type StockLocation = components["schemas"]["StockLocation"];
export type StockLocationDetails = components["schemas"]["StockLocationDetails"];
export type MovementReason = components["schemas"]["MovementReason"];
export type MovementReasonDetails = components["schemas"]["MovementReasonDetails"];
export type FixedKind = components["schemas"]["FixedKind"];
