import { validate } from "../articles/ean";

/** The number range of customer cards (EAN-13, GS1 prefix 2147391). */
export const CARD_PREFIX = "2147391";

export type CardNumberProblem =
  "invalidFormat" | "invalidLength" | "invalidCheckDigit" | "outOfRange";

/**
 * Checks a typed or scanned customer card number: 13 digits (spaces and hyphens are ignored), a valid
 * check digit and the 2147391 prefix. Returns the first rule it breaks, or null.
 */
export function cardNumberProblem(input: string): CardNumberProblem | null {
  const digits = input.replace(/[\s-]/g, "");
  if (!/^\d+$/.test(digits)) return "invalidFormat";
  if (digits.length !== 13) return "invalidLength";
  if (validate(digits) !== "valid") return "invalidCheckDigit";
  return digits.startsWith(CARD_PREFIX) ? null : "outOfRange";
}

/** The number as it is printed on the card: "2147391 12345 6". Other values are returned unchanged. */
export function groupCardNumber(number: string): string {
  if (number.length !== 13) return number;
  return `${number.slice(0, 7)} ${number.slice(7, 12)} ${number.slice(12)}`;
}
