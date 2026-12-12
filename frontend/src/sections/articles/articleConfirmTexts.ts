import type { ConfirmTone } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";
import type { Refused } from "../../api/useResourceApi";
import { formatQuantity } from "../../lib/formatQuantity";

/** The 409 refusals of deleting or deactivating an article that the article pages show a text for. */
export const articleRefusals = ["hasStock", "hasStockMovements", "hasInventoryEntries"] as const;

/** Text of a refused delete or deactivation of the article `name`. */
export function articleRefusalText(result: Refused, name: string): string {
  if (result.code === "hasStock") {
    return t("articles.hasStock", { name, count: formatQuantity(result.stockTotal ?? 0) });
  }
  const key = result.code === "hasStockMovements" ? "hasStockMovements" : "hasInventoryEntries";
  return t(result.count === 1 ? `articles.${key}.one` : `articles.${key}`, {
    name,
    count: result.count,
  });
}

/** Which confirmation an article action shows; decides texts and the confirm button tone. */
export type ArticleConfirmKind = "delete" | "deactivate" | "reactivate";

const tones: Record<ArticleConfirmKind, ConfirmTone> = {
  delete: "danger",
  deactivate: "accent",
  reactivate: "success",
};

/** Title, body, confirm label and tone of the confirmation dialog for one article action. */
export function articleConfirmTexts(kind: ArticleConfirmKind, name: string) {
  return {
    title: t(`articles.${kind}.title`),
    body: t(`articles.${kind}.body`, { name }),
    confirmLabel: t(`articles.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Placeholder props while the dialog is closed. */
export const closedArticleTexts = {
  title: "",
  body: "",
  confirmLabel: "",
  tone: "danger" as const,
};

/** The success message of an article action. */
export function articleDoneText(kind: ArticleConfirmKind, name: string): string {
  if (kind === "delete") return t("articles.deleted", { name });
  return t(kind === "reactivate" ? "articles.reactivated" : "articles.deactivated", { name });
}
