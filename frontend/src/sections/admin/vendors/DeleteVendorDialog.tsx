import { useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { t } from "../../../i18n/de";
import styles from "./DeleteVendorDialog.module.css";

/** Which confirmation the dialog shows; decides texts and the confirm button tone. */
export type VendorConfirmKind = "delete" | "deactivate" | "reactivate";

export interface DeleteVendorDialogProps {
  /** Defaults to "delete". The same dialog also confirms deactivating and reactivating. */
  kind?: VendorConfirmKind;
  /** The vendor to delete; `null` keeps the dialog closed. */
  vendor: { id: string; name: string } | null;
  /** Cancel or Esc. */
  onCancel: () => void;
  /** Resolves `true` when the delete request failed and the dialog should stay open (retry possible). */
  onConfirm: () => Promise<boolean>;
}

const FOCUSABLE = "button:not([disabled])";

export function DeleteVendorDialog({
  vendor,
  kind = "delete",
  onCancel,
  onConfirm,
}: DeleteVendorDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const mounted = useRef(true);
  const titleId = useId();
  const bodyId = useId();
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const open = vendor !== null;

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      cancelRef.current?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const cancel = () => {
    setFailed(false);
    onCancel();
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      cancel();
      return;
    }
    if (event.key !== "Tab") {
      return;
    }
    const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(FOCUSABLE));
    const first = items[0];
    const last = items[items.length - 1];
    if (!first || !last) {
      return;
    }
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  };

  const confirm = async () => {
    if (busy) {
      return;
    }
    setBusy(true);
    setFailed(false);
    let stay: boolean;
    try {
      stay = await onConfirm();
    } catch {
      stay = true;
    }
    if (!mounted.current) {
      return;
    }
    setBusy(false);
    setFailed(stay);
  };

  return (
    <dialog
      ref={dialogRef}
      role="alertdialog"
      className={styles.dialog}
      aria-labelledby={titleId}
      aria-describedby={bodyId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        cancel();
      }}
      onClose={() => {
        if (open) {
          cancel();
        }
      }}
    >
      {vendor && (
        <>
          <h2 id={titleId} className={styles.title}>
            {t(`vendors.${kind}.title`)}
          </h2>
          <p id={bodyId} className={styles.body}>
            {t(`vendors.${kind}.body`, { name: vendor.name })}
          </p>
          {failed && (
            <p role="alert" className={styles.error}>
              {t("vendors.saveFailed")}
            </p>
          )}
          <div className={styles.actions}>
            <button ref={cancelRef} type="button" onClick={cancel}>
              {t("vendors.form.cancel")}
            </button>
            <button
              type="button"
              className={kind === "delete" ? styles.danger : styles[kind]}
              disabled={busy}
              onClick={() => void confirm()}
            >
              {t(`vendors.${kind}.confirm`)}
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
