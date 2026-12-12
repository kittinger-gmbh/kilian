import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t } from "../../../i18n/de";
import { formatPercent } from "./discountLevelFormat";

/** Field labels and value formatting of the discount level history. */
export const discountLevelHistoryFormat: HistoryFormat = {
  fieldLabels: {
    name: t("discountLevels.history.field.name"),
    percent: t("discountLevels.history.field.percent"),
    isDefault: t("discountLevels.history.field.isDefault"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isDefault") {
      return t(
        value === true ? "discountLevels.history.value.yes" : "discountLevels.history.value.no",
      );
    }
    if (field === "percent" && (typeof value === "number" || typeof value === "string")) {
      return formatPercent(Number(value));
    }
    return String(value);
  },
};
