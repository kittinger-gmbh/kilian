import type { ConfirmTone } from "../../../components/ConfirmDialog";
import { t } from "../../../i18n/de";

/** Which confirmation a vendor action shows; decides texts and the confirm button tone. */
export type VendorConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<VendorConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/** Title, body, confirm label and tone of the confirmation dialog for one vendor action. */
export function confirmTexts(kind: VendorConfirmKind, name: string) {
  return {
    title: t(`vendors.${kind}.title`),
    body: t(`vendors.${kind}.body`, { name }),
    confirmLabel: t(`vendors.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Placeholder props while the dialog is closed. */
export const closedTexts = { title: "", body: "", confirmLabel: "", tone: "danger" as const };
