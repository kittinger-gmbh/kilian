/**
 * Money and count math of the point of sale (research R7). Pure functions on integers only: amounts in cents,
 * counts in tenths (decimal(5,1)). The backend `PosMath` must return the same values for the shared vectors of
 * `specs/010-pos-checkout/contracts/pos-math.json`.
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

/** Integer division rounded half away from zero (`denominator` > 0). */
function divideRounded(numerator: number, denominator: number): number {
  const quotient = Math.floor(Math.abs(numerator) / denominator);
  const remainder = Math.abs(numerator) - quotient * denominator;
  const rounded = remainder * 2 >= denominator ? quotient + 1 : quotient;
  return numerator < 0 ? -rounded : rounded;
}

/** A percentage or rate as integer hundredths, so no floating point enters the money arithmetic. */
function hundredths(percent: number): number {
  return Math.round(percent * 100);
}

/** Line amount in cents: count (tenths) × unit price (cents), rounded half away from zero. */
export function lineAmountCents(countTenths: number, unitPriceCents: number): number {
  return divideRounded(countTenths * unitPriceCents, 10);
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
  return lineAmountCents(countTenths, unitPriceCents) - Math.sign(countTenths) * lineDiscountCents;
}

/**
 * Percent line discount in cents (feature 015, customer default or entered percent): the absolute line amount × percent,
 * rounded half away from zero, never above the line amount. Positive also for a return line; `lineTotalCents` moves it
 * towards zero. The line amount is rounded first (research R5).
 */
export function percentLineDiscountCents(
  countTenths: number,
  unitPriceCents: number,
  percent: number,
): number {
  const amount = Math.abs(lineAmountCents(countTenths, unitPriceCents));
  return Math.min(amount, divideRounded(amount * hundredths(percent), 10000));
}

/** Percentage discount of a subtotal in cents, rounded half away from zero. */
export function percentDiscountCents(subtotalCents: number, percent: number): number {
  return divideRounded(subtotalCents * hundredths(percent), 10000);
}

/**
 * Largest-remainder split of a transaction discount over the line totals (cents). The shares sum exactly to the
 * discount, none is negative, ties go to the first line in basket order.
 */
export function distributeCents(
  lineTotalsCents: readonly number[],
  discountCents: number,
): number[] {
  const subtotal = lineTotalsCents.reduce((sum, total) => sum + total, 0);
  const shares = lineTotalsCents.map(() => 0);
  if (subtotal <= 0 || discountCents === 0) {
    return shares;
  }
  const subtotalBig = BigInt(subtotal);
  const fractions = lineTotalsCents.map((total, index) => {
    const product = BigInt(discountCents) * BigInt(total);
    shares[index] = Number(product / subtotalBig);
    return product % subtotalBig;
  });
  const missing = discountCents - shares.reduce((sum, share) => sum + share, 0);
  const order = fractions
    .map((fraction, index) => ({ fraction, index }))
    .sort((a, b) =>
      a.fraction === b.fraction ? a.index - b.index : a.fraction > b.fraction ? -1 : 1,
    );
  for (const { index } of order.slice(0, missing)) {
    shares[index] = (shares[index] ?? 0) + 1;
  }
  return shares;
}

/** Tax contained in a gross amount (cents) at a rate in percent, rounded half away from zero; net = gross − tax. */
export function taxFromGrossCents(
  grossCents: number,
  ratePercent: number,
): { taxCents: number; netCents: number } {
  const rate = hundredths(ratePercent);
  const taxCents = divideRounded(grossCents * rate, 10000 + rate);
  return { taxCents, netCents: grossCents - taxCents };
}

const BILLS_CENTS = [500, 1000, 2000, 5000, 10000];

/** Quick-select amounts for a total: the total itself, then the next 5/10/20/50/100 € bills above it (at most five). */
export function quickSelectsCents(totalCents: number): number[] {
  return [totalCents, ...BILLS_CENTS.filter((bill) => bill > totalCents)].slice(0, 5);
}

const DENOMINATION_CENTS: Record<DenominationKey, number> = {
  n500: 50000,
  n200: 20000,
  n100: 10000,
  n50: 5000,
  n20: 2000,
  n10: 1000,
  n5: 500,
  c200: 200,
  c100: 100,
  c50: 50,
  c20: 20,
  c10: 10,
  c5: 5,
  c2: 2,
  c1: 1,
};

/** Value of one unit of a denomination in cents (the fixture's `denominationsCents`). */
export function denominationValueCents(key: DenominationKey): number {
  return DENOMINATION_CENTS[key];
}

/** Counted total in cents of a denomination count sheet (closing screen). */
export function countedTotalCents(counts: Partial<Record<DenominationKey, number>>): number {
  return (Object.entries(counts) as [DenominationKey, number][]).reduce(
    (sum, [key, count]) => sum + DENOMINATION_CENTS[key] * count,
    0,
  );
}
