import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t } from "../../../i18n/de";
import { formatPercentage } from "./formatPercentage";

/** Field labels and value formatting of the tax rate history. */
export const taxRateHistoryFormat: HistoryFormat = {
  fieldLabels: {
    percentage: t("taxRates.history.field.percentage"),
    isActive: t("taxRates.history.field.isActive"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "common.status.active" : "common.status.inactive");
    }
    if (field === "percentage" && (typeof value === "number" || typeof value === "string")) {
      return formatPercentage(Number(value));
    }
    return String(value);
  },
};
