import type { ConfirmTone } from "../../../components/ConfirmDialog";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "./accountNumber";

/** Which confirmation a proceeds account action shows; decides texts and the confirm button tone. */
export type ProceedsAccountConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<ProceedsAccountConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/**
 * Title, body, confirm label and tone for one action. Deactivating adds the sentence about the
 * categories that keep the account (omitted for none, singular for one).
 */
export function confirmTexts(
  kind: ProceedsAccountConfirmKind,
  accountNumber: number,
  accountName: string,
  categoryCount: number,
) {
  const name = formatAccountLabel(accountNumber, accountName);
  const usedBy =
    kind === "deactivate" && categoryCount > 0
      ? ` ${categoryCount === 1 ? t("proceedsAccounts.deactivate.usedBy.one") : t("proceedsAccounts.deactivate.usedBy.other", { count: categoryCount })}`
      : "";
  return {
    title: t(`proceedsAccounts.${kind}.title`, { name }),
    body: `${t(`proceedsAccounts.${kind}.body`)}${usedBy}`,
    confirmLabel: t(`proceedsAccounts.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Placeholder props while the dialog is closed. */
export const closedTexts = { title: "", body: "", confirmLabel: "", tone: "danger" as const };
