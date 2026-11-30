const quantity = new Intl.NumberFormat("de-DE", { maximumFractionDigits: 3 });

/**
 * A stock quantity, e.g. 2.5 becomes "2,5" and 1234.125 becomes "1.234,125"; a negative total carries a true minus (U+2212), "−1"
 * (design guidelines: signed figures use the true minus).
 */
export function formatQuantity(value: number): string {
  if (value < 0) {
    return `−${quantity.format(-value)}`;
  }
  return quantity.format(value);
}

/** A stock change with its sign: "+3" and, with a true minus (U+2212), "−2". */
export function formatSignedQuantity(value: number): string {
  if (value < 0) {
    return `−${quantity.format(-value)}`;
  }
  return value > 0 ? `+${quantity.format(value)}` : quantity.format(value);
}
