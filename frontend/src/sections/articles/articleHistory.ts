import type {
  HistoryChange,
  HistoryEntry,
  HistoryFormat,
  HistoryValue,
} from "../../components/HistoryList";
import { t } from "../../i18n/de";
import { formatEuro, formatOptionalEuro } from "../../lib/formatEuro";
import { formatSellingPrice } from "../../lib/formatSellingPrice";
import { formatForDisplay } from "../../lib/ean";

/** The EAN snapshot in an `ean` change: `old` or `new` of a Created, Changed or Deleted entry. */
interface EanSnapshot {
  ean: string;
  isCustom: boolean;
}

/** Field labels and value formatting of the article history (vendor and category are snapshots). */
export const articleHistoryFormat: HistoryFormat = {
  fieldLabels: {
    name: t("articles.form.name"),
    manufacturerNumber: t("articles.form.manufacturerNumber"),
    vendor: t("articles.form.vendor"),
    category: t("articles.form.category"),
    buyingPrice: t("articles.form.buyingPrice"),
    sellingPrice: t("articles.form.sellingPrice"),
    valuation: t("articles.form.valuation"),
    isActive: t("common.status"),
    mainEan: t("articles.ean.main.label"),
  },
  formatValue: (field: string, value: HistoryValue): string => {
    // The main EAN without a value (none before, or none now) reads as a dash.
    if (field === "mainEan") return value === null ? "—" : formatForDisplay(String(value));
    // A removed or not yet entered price (commission article, feature 017) is said, not left empty.
    if (field === "sellingPrice") return formatSellingPrice(value as number | string | null);
    if (field === "buyingPrice") return formatOptionalEuro(value as number | string | null);
    if (value === null) return "";
    if (field === "isActive") {
      return t(value === true ? "common.status.active" : "common.status.inactive");
    }
    if (field === "valuation") {
      return formatEuro(Number(value));
    }
    if (field === "vendor") {
      return (value as { name: string }).name;
    }
    if (field === "category") {
      return (value as { displayName: string }).displayName;
    }
    return String(value);
  },
  // An EAN added or removed reads as a sentence, not as "EAN: …".
  formatLine: (_entry: HistoryEntry, change: HistoryChange): string | undefined => {
    if (change.field !== "ean") return undefined;
    const added = change.new !== null;
    const snapshot = (added ? change.new : change.old) as EanSnapshot;
    const line = t(
      added ? "articles.details.history.eanAdded" : "articles.details.history.eanRemoved",
      {
        ean: snapshot.ean,
      },
    );
    return snapshot.isCustom ? `${line}${t("articles.details.history.customEan")}` : line;
  },
};
