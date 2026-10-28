import { ConfirmDialog } from "../../../components/ConfirmDialog";
import type { CategoryListItem } from "./buildTree";
import { cascadeTexts, type StatusKind } from "./cascade";

export interface PendingStatus {
  kind: StatusKind;
  category: CategoryListItem;
}

interface CategoryStatusDialogProps {
  /** `null` keeps the dialog closed. */
  pending: PendingStatus | null;
  /** The loaded list, from which the family named in the confirmation is derived. */
  categories: readonly CategoryListItem[];
  onCancel: () => void;
  /** Resolves `true` when the request failed and the dialog should stay open. */
  onConfirm: () => Promise<boolean>;
}

/** Deactivate / reactivate confirmation with the FR-029 cascade text. */
export function CategoryStatusDialog({
  pending,
  categories,
  onCancel,
  onConfirm,
}: CategoryStatusDialogProps) {
  const texts = pending
    ? cascadeTexts(pending.kind, pending.category, categories)
    : { title: "", body: "", confirmLabel: "", tone: "accent" as const };
  return (
    <ConfirmDialog open={pending !== null} {...texts} onCancel={onCancel} onConfirm={onConfirm} />
  );
}
