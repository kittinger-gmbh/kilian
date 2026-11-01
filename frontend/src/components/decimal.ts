const DECIMAL_PATTERN = /^\d+(?:[.,](\d+))?$/;

export interface ParsedDecimal {
  value: number;
  /** Number of digits after the separator as typed ("20,00" has 2), so callers can limit them. */
  decimals: number;
}

/**
 * Parses a non-negative decimal number typed by the user. Accepts "," or "." as the decimal
 * separator. Returns null for anything else, including thousands separators (e.g. "1.000,5"),
 * signs and empty text.
 */
export function parseDecimal(text: string): ParsedDecimal | null {
  const trimmed = text.trim();
  const match = DECIMAL_PATTERN.exec(trimmed);
  if (!match) {
    return null;
  }
  const value = Number(trimmed.replace(",", "."));
  return Number.isFinite(value) ? { value, decimals: match[1]?.length ?? 0 } : null;
}

/**
 * Parses a stock quantity typed by the user (comma or point, at most three decimals). Returns null for
 * anything else; signs are not part of a quantity (a correction is entered as its sign plus a count).
 */
export function parseQuantity(text: string): number | null {
  const parsed = parseDecimal(text);
  if (parsed === null || parsed.decimals > 3) {
    return null;
  }
  return parsed.value;
}
