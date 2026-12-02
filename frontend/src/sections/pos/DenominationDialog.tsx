import { useEffect, useId, useRef } from "react";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { DenominationCount } from "./DenominationCount";
import { totalCents, type DenominationCounts } from "./denominations";
import styles from "./DenominationDialog.module.css";

export interface DenominationDialogProps {
  open: boolean;
  counts: DenominationCounts;
  onChange: (counts: DenominationCounts) => void;
  /** "Fertig", Esc or the dialog being dismissed. The counts are kept. */
  onClose: () => void;
}

/**
 * The denomination count in a modal dialog, so the page does not scroll while counting. The first count field is focused
 * on opening; Tab runs from field to field (the "−"/"+" steps are skipped) and Enter in the last field closes the dialog.
 */
export function DenominationDialog({ open, counts, onChange, onClose }: DenominationDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      dialog.querySelector<HTMLInputElement>("input")?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClose={() => {
        if (open) {
          onClose();
        }
      }}
    >
      <h2 id={titleId} className={styles.title}>
        {t("pos.closing.count.dialogTitle")}
      </h2>
      <DenominationCount counts={counts} onChange={onChange} onEnter={onClose} />
      <div className={styles.footer}>
        <p className={styles.total} role="status">
          {t("pos.closing.count.total", { amount: formatEuro(totalCents(counts) / 100) })}
        </p>
        <button type="button" tabIndex={0} className={styles.done} onClick={onClose}>
          {t("pos.closing.count.done")}
        </button>
      </div>
    </dialog>
  );
}
