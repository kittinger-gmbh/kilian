import { useEffect, useId, useRef } from "react";
import { t } from "../../i18n/de";
import styles from "../../components/ConfirmDialog.module.css";
import listStyles from "./DuplicateDialog.module.css";
import type { DuplicateMatch } from "./types";

interface DuplicateDialogProps {
  open: boolean;
  /** Same name and Ort. */
  byName: DuplicateMatch[];
  /** Same street, house number, PLZ and Ort. */
  byAddress: DuplicateMatch[];
  /** "Trotzdem speichern": the save goes on. */
  onConfirm: () => void;
  /** "Abbrechen" or Escape: nothing is saved. */
  onCancel: () => void;
}

/** One match: the name as a link to the customer (new tab) and its address; no email or phone. */
function MatchList({ matches }: { matches: DuplicateMatch[] }) {
  return (
    <ul className={listStyles.matches}>
      {matches.map((match) => (
        <li key={match.id}>
          <a href={`/kunden/${match.id}`} target="_blank" rel="noopener noreferrer">
            {match.displayName}
          </a>
          <span className={listStyles.address}>
            {`${match.street ?? ""} ${match.houseNumber ?? ""}`.trim()}
          </span>
          <span className={listStyles.address}>
            {`${match.plz ?? ""} ${match.place ?? ""}`.trim()}
          </span>
        </li>
      ))}
    </ul>
  );
}

/**
 * "Möglicher Doppeleintrag" (FR-008): shown on save when the duplicate check finds customers. It never blocks: the
 * person saves anyway with "Trotzdem speichern" or goes back with "Abbrechen".
 */
export function DuplicateDialog({
  open,
  byName,
  byAddress,
  onConfirm,
  onCancel,
}: DuplicateDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const cancelRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.open) {
      dialog.showModal();
      cancelRef.current?.focus();
    } else if (!open && dialog.open) {
      dialog.close();
    }
  }, [open]);

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onCancel={(event) => {
        // Escape goes through the same path as "Abbrechen".
        event.preventDefault();
        onCancel();
      }}
    >
      {open && (
        <>
          <h2 id={titleId} className={styles.title}>
            {t("customers.duplicate.title")}
          </h2>
          <div className={styles.body}>
            {byName.length > 0 && (
              <section className={listStyles.group}>
                <h3>{t("customers.duplicate.byName")}</h3>
                <MatchList matches={byName} />
              </section>
            )}
            {byAddress.length > 0 && (
              <section className={listStyles.group}>
                <h3>{t("customers.duplicate.byAddress")}</h3>
                <MatchList matches={byAddress} />
              </section>
            )}
          </div>
          <div className={styles.actions}>
            <button
              ref={cancelRef}
              type="button"
              tabIndex={0}
              className={styles.cancel}
              onClick={onCancel}
            >
              {t("common.cancel")}
            </button>
            <button type="button" tabIndex={0} className={styles.accent} onClick={onConfirm}>
              {t("customers.duplicate.confirm")}
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
