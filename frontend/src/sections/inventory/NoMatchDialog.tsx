import { useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import styles from "../../components/FormDialog.module.css";
import { t } from "../../i18n/de";

export interface NoMatchDialogProps {
  /** `ean`: a valid EAN without article; `text`: any other input. */
  kind: "ean" | "text";
  /** The EAN (normalised) or the typed text. */
  input: string;
  /** "Erweiterte Suche" (the default button, focused on open). */
  onAdvancedSearch(): void;
  /** "Abbrechen" and Escape. */
  onCancel(): void;
}

/**
 * The no-match dialog of the manual mode (ui-routes "No-match dialog"): the input found no article. Mounted only while
 * it is open; it returns the focus to the element that opened it when it closes.
 */
export function NoMatchDialog({ kind, input, onAdvancedSearch, onCancel }: NoMatchDialogProps) {
  const baseId = useId();
  const messageId = `${baseId}-message`;
  const dialogRef = useRef<HTMLDialogElement>(null);
  const primaryRef = useRef<HTMLButtonElement>(null);
  // Captured while rendering: the effect below moves the focus, the opener must be the element before.
  const [opener] = useState<HTMLElement | null>(() =>
    document.activeElement instanceof HTMLElement ? document.activeElement : null,
  );

  useEffect(() => {
    const dialog = dialogRef.current;
    dialog?.showModal();
    primaryRef.current?.focus();
    return () => {
      dialog?.close();
      opener?.focus();
    };
  }, [opener]);

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      onCancel();
    }
  };

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={messageId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        onCancel();
      }}
    >
      <p id={messageId}>
        {kind === "ean"
          ? t("inventory.noMatch.ean", { ean: input })
          : t("inventory.noMatch.text", { input })}
      </p>
      <div className={styles.actions}>
        <button
          ref={primaryRef}
          type="button"
          tabIndex={0}
          className={styles.primary}
          onClick={onAdvancedSearch}
        >
          {t("inventory.noMatch.advanced")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </dialog>
  );
}
