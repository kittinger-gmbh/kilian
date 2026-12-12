import type { ConfirmOutcomeTexts, ConfirmTexts } from "../../../components/AdminListPage";
import type { ConfirmTone } from "../../../components/ConfirmDialog";
import { t } from "../../../i18n/de";
import type { VendorListItem } from "./VendorList";

/** Which confirmation a vendor action shows; decides texts and the confirm button tone. */
export type VendorConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<VendorConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/** Title, body, confirm label and tone of the confirmation dialog for one vendor action. */
export function confirmTexts(kind: VendorConfirmKind, name: string): ConfirmTexts {
  return {
    title: t(`vendors.${kind}.title`),
    body: t(`vendors.${kind}.body`, { name }),
    confirmLabel: t(`vendors.${kind}.confirm`),
    tone: tones[kind],
  };
}

const doneKeys = {
  delete: "vendors.deleted",
  deactivate: "vendors.deactivated",
  reactivate: "vendors.reactivated",
} as const;

/** The dialog and the messages after a confirmed vendor action (list and details page). */
export const vendorOutcomeTexts: ConfirmOutcomeTexts<VendorListItem> = {
  confirm: confirmTexts,
  done: (kind, vendor) => t(doneKeys[kind], { name: vendor.name }),
  conflict: t("vendors.conflict"),
  gone: t("vendors.gone"),
  refused: (result, vendor) =>
    t(result.code === "hasArticles" ? "vendors.hasArticles" : "vendors.hasStockMovements", {
      name: vendor.name,
      count: result.count,
    }),
};

/** The accessible names of the row actions of one vendor. */
export const vendorActionLabels = (name: string) => ({
  edit: t("vendors.action.edit.label", { name }),
  deactivate: t("vendors.action.deactivate.label", { name }),
  reactivate: t("vendors.action.reactivate.label", { name }),
  delete: t("vendors.action.delete.label", { name }),
});
