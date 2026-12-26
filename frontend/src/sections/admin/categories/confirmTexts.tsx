import { Link } from "react-router";
import type { ConfirmOutcomeTexts } from "../../../components/AdminListPage";
import { t } from "../../../i18n/de";
import type { CategoryListItem } from "./buildTree";
import { cascadeTexts, successText } from "./cascade";

/** The accessible names of the row actions of one category. */
export const categoryActionLabels = (displayName: string) => ({
  edit: t("categories.action.edit.label", { name: displayName }),
  deactivate: t("categories.action.deactivate.label", { name: displayName }),
  reactivate: t("categories.action.reactivate.label", { name: displayName }),
  delete: t("categories.action.delete.label", { name: displayName }),
});

/**
 * The dialog and the messages after a confirmed category action. A status change names the family in `categories`
 * (the cascade, FR-029); `target` is the item as the list knows it and `fallbackChanged` what the message names
 * when the response does not list the changed categories.
 */
export function categoryOutcomeTexts<T extends { displayName: string }>(
  categories: readonly CategoryListItem[],
  target: (item: T) => CategoryListItem,
  fallbackChanged: (item: T) => readonly { displayName: string }[],
): ConfirmOutcomeTexts<T> {
  return {
    confirm: (kind, _name, item) =>
      kind === "delete"
        ? {
            title: t("categories.delete.title"),
            body: t("categories.delete.body", { name: item.displayName }),
            confirmLabel: t("categories.delete.confirm"),
            tone: "danger",
          }
        : cascadeTexts(kind, target(item), categories),
    done: (kind, item, result) => {
      if (kind === "delete") {
        return t("categories.deleted", { name: item.displayName });
      }
      const data = result.data as { changed?: { displayName: string }[] } | undefined;
      return successText(kind, data?.changed ?? fallbackChanged(item));
    },
    conflict: t("categories.conflict"),
    gone: t("categories.gone"),
    refused: (result, item) => {
      if (result.code === "builtInCategory") {
        return t("categories.builtInRefused");
      }
      if (result.code === "inUse") {
        return result.count === 1
          ? t("categories.inUse.one")
          : t("categories.inUse.other", { count: result.count });
      }
      if (result.code === "hasArticles") {
        return t("categories.hasArticles.delete", {
          name: item.displayName,
          count: result.count,
        });
      }
      // Stays until closed; the link leads to the account that has to be reactivated first.
      return (
        <>
          {t("categories.reactivationBlocked.before")}
          <Link to={`/admin/konten/${result.blockedBy?.id}`}>{result.blockedBy?.label}</Link>
          {t("categories.reactivationBlocked.after")}
        </>
      );
    },
  };
}
