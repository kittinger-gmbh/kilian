import type { ConfirmTone } from "../../../components/ConfirmDialog";
import { t } from "../../../i18n/de";
import { formatPercentage } from "./formatPercentage";

/** Which confirmation a tax rate action shows; decides texts and the confirm button tone. */
export type TaxRateConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<TaxRateConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/**
 * Title, body, confirm label and tone for one action. Deactivating adds the sentence about the
 * accounts that keep the rate (omitted for none, singular for one).
 */
export function confirmTexts(kind: TaxRateConfirmKind, percentage: number, accountCount: number) {
  const name = formatPercentage(percentage);
  const usedBy =
    kind === "deactivate" && accountCount > 0
      ? ` ${accountCount === 1 ? t("taxRates.deactivate.usedBy.one") : t("taxRates.deactivate.usedBy.other", { count: accountCount })}`
      : "";
  return {
    title: t(`taxRates.${kind}.title`, { name }),
    body: `${t(`taxRates.${kind}.body`)}${usedBy}`,
    confirmLabel: t(`taxRates.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Placeholder props while the dialog is closed. */
export const closedTexts = { title: "", body: "", confirmLabel: "", tone: "danger" as const };
