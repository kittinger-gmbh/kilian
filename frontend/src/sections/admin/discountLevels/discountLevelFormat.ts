import { t } from "../../../i18n/de";

/** "10 %", "12,5 %": the German decimal comma, at most two decimals, a space before the sign. */
export function formatPercent(value: number): string {
  return t("discountLevels.percent", {
    percent: value.toLocaleString("de-DE", { maximumFractionDigits: 2 }),
  });
}

/**
 * Reads a typed percentage ("7,5", "7.5", "-1"). `null` when the text is not a number at all.
 * The range and the decimal places are checked by the form.
 */
export function parsePercent(text: string): number | null {
  const trimmed = text.trim();
  if (!/^-?\d+([.,]\d+)?$/.test(trimmed)) {
    return null;
  }
  return Number(trimmed.replace(",", "."));
}
