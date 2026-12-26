import type { components } from "../../../api/schema";
import { t } from "../../../i18n/de";

/**
 * The account kinds (research R2): asset accounts 2000 to 2999, clearing accounts 3000 to 3999 (Verrechnungskonto, feature 017) and
 * proceeds accounts 4000 to 4999.
 */
export type AccountKind = components["schemas"]["AccountKind"];

const PATTERN = /^\d{4}$/;

const KIND_LABELS = {
  asset: "accounts.type.asset",
  clearing: "accounts.type.clearing",
  proceeds: "accounts.type.proceeds",
} as const satisfies Record<AccountKind, string>;

/** The type text of an account kind ("Aktivkonto" / "Verrechnungskonto" / "Erlöskonto"). */
export function kindLabel(kind: AccountKind): string {
  return t(KIND_LABELS[kind]);
}

/** The kind of an account number, or `null` outside both ranges. */
export function accountKindOf(accountNumber: number): AccountKind | null {
  if (accountNumber >= 2000 && accountNumber <= 2999) return "asset";
  if (accountNumber >= 3000 && accountNumber <= 3999) return "clearing";
  if (accountNumber >= 4000 && accountNumber <= 4999) return "proceeds";
  return null;
}

/** Parses an account number: exactly four digits within 2000 to 4999, else `null`. */
export function parseAccountNumber(text: string): number | null {
  const trimmed = text.trim();
  if (!PATTERN.test(trimmed)) {
    return null;
  }
  const value = Number(trimmed);
  return accountKindOf(value) === null ? null : value;
}

/** Four digits that are in no range (the form shows the range message for them at once). */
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
