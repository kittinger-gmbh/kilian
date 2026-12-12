import type { ConfirmOutcomeTexts, ConfirmTexts } from "../../../components/AdminListPage";
import type { ConfirmTone } from "../../../components/ConfirmDialog";
import { t, type MessageKey } from "../../../i18n/de";

/** Which confirmation a register action shows; decides texts and the confirm button tone. */
export type RegisterConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<RegisterConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/** Title, body, confirm label and tone of one register action. */
export function registerConfirmTexts(kind: RegisterConfirmKind, name: string): ConfirmTexts {
  return {
    title: t(`registers.${kind}.title`, { name }),
    body: t(`registers.${kind}.body`),
    confirmLabel: t(`registers.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** The German text of a refusal code; anything unknown shows the generic save failure. */
export function refusalText(code: string): MessageKey {
  switch (code) {
    case "dayOpen":
      return "registers.refusal.dayOpen";
    case "hasRegisterTransactions":
      return "registers.refusal.hasTransactions";
    case "accountLocked":
      return "registers.refusal.accountLocked";
    default:
      return "common.saveFailed";
  }
}

const doneKeys = {
  delete: "registers.deleted",
  deactivate: "registers.deactivated",
  reactivate: "registers.reactivated",
} as const;

/** The dialog and the messages after a confirmed register action (list and details page). */
export const registerOutcomeTexts: ConfirmOutcomeTexts<{ name: string }> = {
  confirm: registerConfirmTexts,
  done: (kind, register) => t(doneKeys[kind], { name: register.name }),
  conflict: t("registers.form.conflict"),
  gone: t("registers.gone"),
  refused: (result) => t(refusalText(result.code)),
};

/** The accessible names of the row actions of one register. */
export const registerActionLabels = (name: string) => ({
  edit: t("registers.action.edit.label", { name }),
  deactivate: t("registers.action.deactivate.label", { name }),
  reactivate: t("registers.action.reactivate.label", { name }),
  delete: t("registers.action.delete.label", { name }),
});
