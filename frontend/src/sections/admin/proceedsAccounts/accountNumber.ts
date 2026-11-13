import type { components } from "../../../api/schema";
import { t } from "../../../i18n/de";

/** The two account kinds (research R2): asset accounts 2000 to 2999, proceeds accounts 4000 to 4999. */
export type AccountKind = components["schemas"]["AccountKind"];

const PATTERN = /^\d{4}$/;

/** The type text of an account kind ("Aktivkonto" / "Erlöskonto"). */
export function kindLabel(kind: AccountKind): string {
  return t(kind === "asset" ? "accounts.type.asset" : "accounts.type.proceeds");
}

/** The kind of an account number, or `null` outside both ranges. */
export function accountKindOf(accountNumber: number): AccountKind | null {
  if (accountNumber >= 2000 && accountNumber <= 2999) return "asset";
  if (accountNumber >= 4000 && accountNumber <= 4999) return "proceeds";
  return null;
}

/** Parses an account number: exactly four digits within 2000 to 2999 or 4000 to 4999, else `null`. */
export function parseAccountNumber(text: string): number | null {
  const trimmed = text.trim();
  if (!PATTERN.test(trimmed)) {
    return null;
  }
  const value = Number(trimmed);
  return accountKindOf(value) === null ? null : value;
}

/** Four digits that are in neither range (the form shows the range message for them at once). */
export function isOutOfRange(text: string): boolean {
  const trimmed = text.trim();
  return PATTERN.test(trimmed) && accountKindOf(Number(trimmed)) === null;
}

export function isValidAccountNumber(text: string): boolean {
  return parseAccountNumber(text) !== null;
}

/** Display text of an account, e.g. "4020 – Erlöse 20 %". */
export function formatAccountLabel(accountNumber: number, name: string): string {
  return `${accountNumber} – ${name}`;
}
