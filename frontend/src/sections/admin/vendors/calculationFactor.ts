import { parseDecimal } from "../../../components/decimal";

const numberFormat = new Intl.NumberFormat("de-DE", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

/**
 * Parses a calculation factor typed by the user. Accepts "," or "." as the
 * decimal separator. Returns null for anything else, including thousands
 * separators (e.g. "1.000,5") and empty text.
 */
export function parseCalculationFactor(text: string): number | null {
  return parseDecimal(text)?.value ?? null;
}

/** Formats a calculation factor for display in German notation, e.g. 2.5 -> "2,50". */
export function formatCalculationFactor(value: number): string {
  return numberFormat.format(value);
}
