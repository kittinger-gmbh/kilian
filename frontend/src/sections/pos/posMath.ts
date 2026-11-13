/**
 * Money and count math of the point of sale (research R7). Pure functions on integers only: amounts in cents,
 * counts in tenths (decimal(5,1)). The backend `PosMath` must return the same values for the shared vectors of
 * `specs/010-pos-checkout/contracts/pos-math.json`.
 *
 * Stub: the signatures are fixed, the implementation follows with the Sonnet task T013.
 */

/** The denominations of the closing screen (fixture key `denominationsCents`). */
export type DenominationKey =
  | "n500"
  | "n200"
  | "n100"
  | "n50"
  | "n20"
  | "n10"
  | "n5"
  | "c200"
  | "c100"
  | "c50"
  | "c20"
  | "c10"
  | "c5"
  | "c2"
  | "c1";

const NOT_IMPLEMENTED = "posMath: not implemented yet (T013)";

/** Line amount in cents: count (tenths) × unit price (cents), rounded half away from zero. */
export function lineAmountCents(countTenths: number, unitPriceCents: number): number {
  void countTenths;
  void unitPriceCents;
  throw new Error(NOT_IMPLEMENTED);
}

/**
 * Line total in cents: the line amount minus the positive line discount, moved towards zero for returns
 * (a return with a discount of 1,00 € on −10,90 € is −9,90 €).
 */
export function lineTotalCents(
  countTenths: number,
  unitPriceCents: number,
  lineDiscountCents: number,
): number {
  void countTenths;
  void unitPriceCents;
  void lineDiscountCents;
  throw new Error(NOT_IMPLEMENTED);
}

/** Percentage discount of a subtotal in cents, rounded half away from zero. */
export function percentDiscountCents(subtotalCents: number, percent: number): number {
  void subtotalCents;
  void percent;
  throw new Error(NOT_IMPLEMENTED);
}

/**
 * Largest-remainder split of a transaction discount over the line totals (cents). The shares sum exactly to the
 * discount, none is negative, ties go to the first line in basket order.
 */
export function distributeCents(
  lineTotalsCents: readonly number[],
  discountCents: number,
): number[] {
  void lineTotalsCents;
  void discountCents;
  throw new Error(NOT_IMPLEMENTED);
}

/** Tax contained in a gross amount (cents) at a rate in percent, rounded half away from zero; net = gross − tax. */
export function taxFromGrossCents(
  grossCents: number,
  ratePercent: number,
): { taxCents: number; netCents: number } {
  void grossCents;
  void ratePercent;
  throw new Error(NOT_IMPLEMENTED);
}

/** Quick-select amounts for a total: the total itself, then the next 5/10/20/50/100 € bills above it (at most five). */
export function quickSelectsCents(totalCents: number): number[] {
  void totalCents;
  throw new Error(NOT_IMPLEMENTED);
}

/** Value of one unit of a denomination in cents (the fixture's `denominationsCents`). */
export function denominationValueCents(key: DenominationKey): number {
  void key;
  throw new Error(NOT_IMPLEMENTED);
}

/** Counted total in cents of a denomination count sheet (closing screen). */
export function countedTotalCents(counts: Partial<Record<DenominationKey, number>>): number {
  void counts;
  throw new Error(NOT_IMPLEMENTED);
}
