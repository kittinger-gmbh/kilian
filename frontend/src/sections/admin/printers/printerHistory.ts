import type { HistoryEntry, HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { formatDate } from "../../../components/formatStamp";
import { t } from "../../../i18n/de";

// The history lines of a printer (ui-routes.md "Admin details page", item 4): "Angelegt", "Umbenannt: {alt} → {neu}",
// "Als Standarddrucker festgelegt" / "Nicht mehr Standarddrucker", "Zugang erneuert (gültig bis …)", "Zugang entzogen".
// Status changes and queue clearing are not in the history (FR-005a).

/** The expiry of a certificate as the history stores it (an ISO stamp); anything else is shown as it is. */
function expiryText(value: HistoryValue): string {
  if (typeof value !== "string") return String(value);
  return Number.isNaN(new Date(value).getTime()) ? value : formatDate(value);
}

/** One line per change; the creation shows only "Angelegt" (no field lines). */
function line(
  entry: HistoryEntry,
  field: string,
  change: { old: HistoryValue; new: HistoryValue },
) {
  if (entry.event === "Created") return "";
  if (field === "name") {
    return t("printers.history.renamed", {
      from: String(change.old ?? ""),
      to: String(change.new ?? ""),
    });
  }
  if (field === "isDefault") {
    return change.new === true
      ? t("printers.history.defaultSet")
      : t("printers.history.defaultUnset");
  }
  if (field === "certificate") {
    return change.new === null
      ? t("printers.history.certRevoked")
      : t("printers.history.certRenewed", { date: expiryText(change.new) });
  }
  return undefined;
}

/** Field labels and line texts of the printer history (shared `HistoryList`). */
export const printerHistoryFormat: HistoryFormat = {
  fieldLabels: {
    name: t("printers.field.name"),
    isDefault: t("printers.badge.default"),
    certificate: t("printers.history.field.certificate"),
  },
  formatLine: (entry, change) => line(entry, change.field, change),
};
