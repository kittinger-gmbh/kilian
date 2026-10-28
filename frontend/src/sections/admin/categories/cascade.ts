import type { ConfirmTone } from "../../../components/ConfirmDialog";
import { t } from "../../../i18n/de";
import type { CategoryListItem } from "./buildTree";

export type StatusKind = "deactivate" | "reactivate";

const tones: Record<StatusKind, ConfirmTone> = { deactivate: "accent", reactivate: "success" };

/** „A“, „B“ und „C“ without the outer quotes of the first and last (the template adds them). */
function joinNames(names: readonly string[]): string {
  const last = names[names.length - 1] ?? "";
  const first = names.slice(0, -1);
  return first.length === 0 ? last : `${first.join("“, „")}“${t("categories.and")}„${last}`;
}

/**
 * Title, body, confirm label and tone of the status confirmation (FR-029), built from the loaded
 * list: the family that would change is named, already deactivated subcategories are not.
 */
export function cascadeTexts(
  kind: StatusKind,
  target: CategoryListItem,
  categories: readonly CategoryListItem[],
) {
  const subs = categories.filter((c) => c.parentId === target.id);
  let body: string;
  if (kind === "deactivate") {
    const active = subs.filter((c) => c.isActive).map((c) => c.name);
    body =
      active.length === 0
        ? t("categories.deactivate.single", { name: target.displayName })
        : active.length === 1
          ? t("categories.deactivate.family.one", {
              name: target.displayName,
              children: active[0]!,
            })
          : t("categories.deactivate.family.other", {
              name: target.displayName,
              count: active.length,
              children: joinNames(active),
            });
  } else {
    const parent = target.parentId ? categories.find((c) => c.id === target.parentId) : undefined;
    body =
      parent && !parent.isActive
        ? t("categories.reactivate.withParent", { name: target.displayName, parent: parent.name })
        : subs.some((c) => !c.isActive)
          ? t("categories.reactivate.parentKeepsChildren", { name: target.displayName })
          : t("categories.reactivate.single", { name: target.displayName });
  }
  return {
    title: t(`categories.${kind}.title`),
    body,
    confirmLabel: t(`categories.${kind}.confirm`),
    tone: tones[kind],
  };
}

/** Status message after the server answered; `changed` lists every category the request changed. */
export function successText(kind: StatusKind, changed: readonly { displayName: string }[]): string {
  const key = kind === "deactivate" ? "deactivated" : "reactivated";
  return changed.length === 1
    ? t(`categories.${key}.one`, { name: changed[0]!.displayName })
    : t(`categories.${key}.other`, { count: changed.length });
}
