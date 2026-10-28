const PATTERN = /^\d{4}$/;
const MIN = 4000;
const MAX = 4999;

/** Parses a proceeds account number: exactly four digits within 4000 to 4999, else `null`. */
export function parseAccountNumber(text: string): number | null {
  const trimmed = text.trim();
  if (!PATTERN.test(trimmed)) {
    return null;
  }
  const value = Number(trimmed);
  return value >= MIN && value <= MAX ? value : null;
}

export function isValidAccountNumber(text: string): boolean {
  return parseAccountNumber(text) !== null;
}

/** Display text of an account, e.g. "4020 – Erlöse 20 %". */
export function formatAccountLabel(accountNumber: number, name: string): string {
  return `${accountNumber} – ${name}`;
}
