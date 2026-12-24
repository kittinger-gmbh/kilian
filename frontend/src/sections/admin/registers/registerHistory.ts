import type { HistoryFormat, HistoryValue } from "../../../components/HistoryList";
import { t } from "../../../i18n/de";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";

/** Field labels and value formatting of the register history. */
export const registerHistoryFormat: HistoryFormat = {
  fieldLabels: {
    name: t("registers.history.field.name"),
    location: t("registers.history.field.location"),
    account: t("registers.history.field.account"),
    isActive: t("registers.history.field.isActive"),
    receiptPrinter: t("registers.history.field.receiptPrinter"),
    yearlyReceiptChecked: t("registers.history.field.yearlyReceiptChecked"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "common.status.active" : "common.status.inactive");
    }
    if (field === "receiptPrinter" && typeof value === "object") {
      return (value as { name: string }).name;
    }
    if (field === "location" && typeof value === "object") {
      return (value as { name: string }).name;
    }
    if (field === "account" && typeof value === "object") {
      const account = value as { accountNumber: number | string; name: string };
      return formatAccountLabel(Number(account.accountNumber), account.name);
    }
    return String(value);
  },
};
