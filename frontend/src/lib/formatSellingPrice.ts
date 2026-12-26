import { t } from "../i18n/de";
import { formatEuro } from "./formatEuro";

/** A selling price as shown in the article views; a commission article without one has a "freier Preis" (feature 017). */
export function formatSellingPrice(value: number | string | null): string {
  return value === null ? t("articles.price.free") : formatEuro(Number(value));
}
