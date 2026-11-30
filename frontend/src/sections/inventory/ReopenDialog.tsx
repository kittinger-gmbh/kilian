import { ConfirmDialog } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { entryCountText } from "./formatSigned";
import { runName } from "./inventoryTexts";
import type { InventoryRun, RevaluationPreview } from "./types";
import styles from "./InventoryDialog.module.css";

export interface ReopenDialogProps {
  run: InventoryRun;
  /** The valuations that reopening changes; `null` while not loaded. */
  preview: RevaluationPreview | null;
  /** "Wieder öffnen": the parent sends the reopen request. A thrown error keeps the dialog open with a message. */
  onConfirm: () => Promise<void>;
  onCancel: () => void;
}

/** "Wieder öffnen" of a closed run: a confirmation with the revaluation warning when valuations change. */
export function ReopenDialog({ run, preview, onConfirm, onCancel }: ReopenDialogProps) {
  const name = runName(run);
  const items = preview?.items ?? [];
  return (
    <ConfirmDialog
      open
      title={t("inventory.reopen.title", { name })}
      body={
        <>
          <p className={styles.text}>{t("inventory.reopen.body")}</p>
          {items.length > 0 && (
            <div className={styles.warning}>
              <p>{t("inventory.reopen.revaluation")}</p>
              <ul>
                {items.map((item) => (
                  <li key={item.article.id}>
                    {t("inventory.reopen.revaluation.item", {
                      article: item.article.name,
                      from: formatEuro(item.oldValuation),
                      to: formatEuro(item.newValuation),
                      entries: entryCountText(item.entryCount),
                    })}
                  </li>
                ))}
              </ul>
            </div>
          )}
        </>
      }
      confirmLabel={t("inventory.reopen.confirm")}
      tone="success"
      onCancel={onCancel}
      onConfirm={async () => {
        await onConfirm();
        return false;
      }}
    />
  );
}
