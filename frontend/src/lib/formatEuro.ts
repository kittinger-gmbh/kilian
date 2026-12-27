const euro = new Intl.NumberFormat("de-DE", { style: "currency", currency: "EUR" });

/** A price as shown in the article views, e.g. 9.9 becomes "9,90 €" (with a no-break space). */
export function formatEuro(value: number): string {
  return euro.format(value);
}

/** A stored price or amount that may be missing: a dash, never "0,00 €". */
export function formatOptionalEuro(value: number | string | null): string {
  return value === null ? "–" : formatEuro(Number(value));
}
