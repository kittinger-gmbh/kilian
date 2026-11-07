import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { formatQuantity } from "../stock/formatQuantity";

/** A signed amount of money with a true minus (U+2212): "+2,00 €", "−6,60 €", "0,00 €". */
export function formatSignedEuro(value: number): string {
  if (value < 0) {
    return `−${formatEuro(-value)}`;
  }
  return value > 0 ? `+${formatEuro(value)}` : formatEuro(value);
}

/** Stock quantities with a true minus for negative stock. */
export function formatStock(value: number): string {
  return value < 0 ? `−${formatQuantity(-value)}` : formatQuantity(value);
}

/** The number of entries with its noun: "1 Eintrag", "4 Einträge". */
export function entryCountText(count: number): string {
  return t(count === 1 ? "inventory.entries.one" : "inventory.entries.other", { count });
}
