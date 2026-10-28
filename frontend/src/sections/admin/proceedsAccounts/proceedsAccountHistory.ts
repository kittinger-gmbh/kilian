import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t } from "../../../i18n/de";
import { formatPercentage } from "../taxRates/formatPercentage";

/** Field labels and value formatting of the proceeds account history. */
export const proceedsAccountHistoryFormat: HistoryFormat = {
  fieldLabels: {
    accountNumber: t("proceedsAccounts.history.field.accountNumber"),
    name: t("proceedsAccounts.history.field.name"),
    taxRate: t("proceedsAccounts.history.field.taxRate"),
    isActive: t("proceedsAccounts.history.field.isActive"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "common.status.active" : "common.status.inactive");
    }
    if (field === "taxRate" && typeof value === "object") {
      return formatPercentage(Number((value as { percentage: number | string }).percentage));
    }
    return String(value);
  },
};
