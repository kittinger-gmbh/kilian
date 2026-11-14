import { ConfirmDialog } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";
import type { EditableMovementType } from "./types";

export interface FinalizeDialogProps {
  open: boolean;
  type: EditableMovementType;
  /** What will be booked, e.g. "2 Artikel, insgesamt 7,5 Stück, in Regal, Keller." */
  summary: string;
  onCancel: () => void;
  /** Resolves `true` when the request failed and the dialog stays open. */
  onConfirm: () => Promise<boolean>;
}

/** The confirmation before a movement is booked into stock (ui-routes "Dialogs", Finalize). */
export function FinalizeDialog({ open, type, summary, onCancel, onConfirm }: FinalizeDialogProps) {
  return (
    <ConfirmDialog
      open={open}
      title={t(`stock.finalize.title.${type}`)}
      body={`${summary} ${t("stock.finalize.warning")}`}
      confirmLabel={t("stock.finalize.confirm")}
      tone="success"
      onCancel={onCancel}
      onConfirm={onConfirm}
    />
  );
}
