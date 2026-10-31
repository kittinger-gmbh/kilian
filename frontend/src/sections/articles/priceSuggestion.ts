/** The largest selling price the system accepts, in cents (99.999,99 euro). */
const MAXIMUM_CENTS = 9999999;

/**
 * Suggests the selling price (research R6) in integer arithmetic. `buyingCents` is the buying price
 * in cents, `factorHundredths` the vendor's calculation factor ("2,50" is 250). The raw product is
 * in units of 1/10.000 euro; it is rounded half up to the next 10 cents and never below 10 cents.
 * A suggestion above the maximum is reported instead of being returned as a price.
 */
export function suggest(
  buyingCents: number,
  factorHundredths: number,
): number | { exceedsMaximum: true } {
  const raw = buyingCents * factorHundredths;
  const cents = Math.max(10, Math.floor((raw + 500) / 1000) * 10);
  return cents > MAXIMUM_CENTS ? { exceedsMaximum: true } : cents;
}
