import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t } from "../../../i18n/de";
import { formatCalculationFactor } from "./calculationFactor";

/** Field labels and value formatting of the vendor history. */
export const vendorHistoryFormat: HistoryFormat = {
  fieldLabels: {
    name: t("vendors.history.field.name"),
    calculationFactor: t("vendors.history.field.calculationFactor"),
    isActive: t("vendors.history.field.isActive"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "vendors.status.active" : "vendors.status.inactive");
    }
    if (field === "calculationFactor" && typeof value === "number") {
      return formatCalculationFactor(value);
    }
    return String(value);
  },
};
