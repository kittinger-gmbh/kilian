import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t } from "../../../i18n/de";
import { formatPercentage } from "./formatPercentage";
import { RKSV_OPTIONS, rksvLabel } from "./rksv";

/** Field labels and value formatting of the tax rate history. */
export const taxRateHistoryFormat: HistoryFormat = {
  fieldLabels: {
    percentage: t("taxRates.history.field.percentage"),
    isActive: t("taxRates.history.field.isActive"),
    rksvCategory: t("taxRates.history.field.rksvCategory"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "common.status.active" : "common.status.inactive");
    }
    if (field === "rksvCategory") {
      const option = RKSV_OPTIONS.find((o) => o.value === value);
      return option ? rksvLabel(option.letter) : String(value);
    }
    if (field === "percentage" && (typeof value === "number" || typeof value === "string")) {
      return formatPercentage(Number(value));
    }
    return String(value);
  },
};
