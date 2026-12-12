import { ConflictError } from "../../api/client";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import type { RegisterTransaction } from "./types";

/** Reads a typed euro amount ("165,6", "165.60") into cents; null when it is no amount. */
export function parseAmountCents(text: string): number | null {
  const match = /^(\d{1,7})(?:[.,](\d{0,2}))?$/.exec(text.trim());
  return match ? Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0")) : null;
}

/** Cents as the text of the total field ("165,60"). */
export const amountText = (cents: number) => formatEuro(cents / 100).replace(/[^\d,]/g, "");

export const euros = (cents: number) => formatEuro(cents / 100);

/** The German text of a refusal (409) of the closing. */
export function refusalText(error: ConflictError): string {
  switch (error.code) {
    case "lastNumberChanged":
      return t("pos.refusal.lastNumberChanged");
    case "noOpenDay":
      return t("pos.refusal.noOpenDay");
    case "countMismatch":
      return t("pos.closing.hint");
    case "cardPaymentRunning":
      return t("pos.refusal.cardPaymentRunning");
    default:
      return t("pos.refusal.other");
  }
}

/** The payment method of a transaction ("Zahlart"); a transaction without one shows a dash. */
export function paymentMethodText(method: RegisterTransaction["paymentMethod"]): string {
  switch (method) {
    case "cash":
      return t("pos.tx.paymentMethod.cash");
    case "card":
      return t("pos.tx.paymentMethod.card");
    case "cashAndCard":
      return t("pos.tx.paymentMethod.cashAndCard");
    default:
      return "–";
  }
}

/** An optional amount of the receipt list (generated as `number | string | null`); a dash without one. */
export function optionalEuro(value: number | string | null | undefined): string {
  return value === null || value === undefined ? "–" : formatEuro(Number(value));
}
