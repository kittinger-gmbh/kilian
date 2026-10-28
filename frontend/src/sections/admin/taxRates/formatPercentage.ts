const formatter = new Intl.NumberFormat("de-DE", { maximumFractionDigits: 2 });

/** German display of a tax rate: decimal comma, no trailing zeros, no-break space before "%" (FR-007). */
export function formatPercentage(value: number): string {
  return `${formatter.format(value)}\u00a0%`;
}
