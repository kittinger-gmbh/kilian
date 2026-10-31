import { ConfirmDialog } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";

export interface CreateArticlePromptProps {
  open: boolean;
  /** What was typed or scanned: an EAN or a name. */
  input: string;
  vendorName: string;
  /** Opens the article form with the input and the vendor preset; the editor navigates. */
  onCreate: () => void;
  /** Keeps the input in the editor. */
  onCancel: () => void;
}

/** Offered by a delivery when no article matches (ui-routes, "Create prompt"). */
export function CreateArticlePrompt({
  open,
  input,
  vendorName,
  onCreate,
  onCancel,
}: CreateArticlePromptProps) {
  return (
    <ConfirmDialog
      open={open}
      title={t("stock.create.title")}
      body={t("stock.create.body", { input, vendor: vendorName })}
      confirmLabel={t("stock.create.confirm")}
      tone="accent"
      onCancel={onCancel}
      onConfirm={() => {
        onCreate();
        return Promise.resolve(false);
      }}
    />
  );
}
