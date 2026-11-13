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
export function registerConfirmTexts(kind: RegisterConfirmKind, name: string) {
  return {
    title: t(`registers.${kind}.title`, { name }),
    body: t(`registers.${kind}.body`),
    confirmLabel: t(`registers.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Placeholder props while the dialog is closed. */
export const closedRegisterTexts = {
  title: "",
  body: "",
  confirmLabel: "",
  tone: "danger" as const,
};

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
