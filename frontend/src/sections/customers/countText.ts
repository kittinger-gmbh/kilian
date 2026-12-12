import { t } from "../../i18n/de";

/** "38 von 120 Kunden" while a filter or the switch narrows the list, "120 Kunden" otherwise, "1 Kunde" for one. */
export function formatCount(matches: number, total: number): string {
  if (matches !== total) return t("customers.list.count", { x: matches, y: total });
  return total === 1 ? t("customers.count.one") : t("customers.count.all", { total });
}
