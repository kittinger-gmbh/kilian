import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t } from "../../../i18n/de";

/** Field labels and value formatting of the category history (parent and account are snapshots). */
export const categoryHistoryFormat: HistoryFormat = {
  fieldLabels: {
    name: t("categories.history.field.name"),
    parent: t("categories.history.field.parent"),
    proceedsAccount: t("categories.history.field.proceedsAccount"),
    isActive: t("categories.history.field.isActive"),
    noCustomerDiscount: t("categories.history.field.noCustomerDiscount"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "common.status.active" : "common.status.inactive");
    }
    if (field === "noCustomerDiscount") {
      return t(value === true ? "categories.history.value.yes" : "categories.history.value.no");
    }
    if (typeof value === "object") {
      const snapshot = value as { accountNumber?: number; name: string };
      return snapshot.accountNumber === undefined
        ? snapshot.name
        : `${snapshot.accountNumber} – ${snapshot.name}`;
    }
    return String(value);
  },
};
