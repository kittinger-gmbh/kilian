import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { t } from "../i18n/de";
import styles from "./ConfirmDialog.module.css";

/** Colour of the confirm button: delete is danger, deactivate accent, reactivate success; neutral is the outline cancel style. */
export type ConfirmTone = "danger" | "accent" | "success" | "neutral";

export interface ConfirmDialogProps {
  /** `false` keeps the dialog closed; the texts below are only rendered while it is open. */
  open: boolean;
  title: string;
  body: ReactNode;
  confirmLabel: string;
  /** The label of the second button; "Abbrechen" when omitted. Esc does the same. */
  cancelLabel?: string;
  tone: ConfirmTone;
  /** The confirm button stays disabled while true (a typed name that does not match yet). */
  confirmDisabled?: boolean;
  /** Cancel or Esc. */
  onCancel: () => void;
  /** Resolves `true` when the request failed and the dialog should stay open (retry possible). */
  onConfirm: () => Promise<boolean>;
}

const FOCUSABLE = "button:not([disabled])";

export function ConfirmDialog({
  open,
  title,
  body,
  confirmLabel,
  cancelLabel,
  tone,
  confirmDisabled = false,
  onCancel,
  onConfirm,
}: ConfirmDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const mounted = useRef(true);
  const titleId = useId();
  const bodyId = useId();
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);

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
      {open && (
        <>
          <h2 id={titleId} className={styles.title}>
            {title}
          </h2>
          <div id={bodyId} className={styles.body}>
            {body}
          </div>
          {failed && (
            <p role="alert" className={styles.error}>
              {t("common.saveFailed")}
            </p>
          )}
          <div className={styles.actions}>
            <button
              ref={cancelRef}
              type="button"
              tabIndex={0}
              className={styles.cancel}
              onClick={cancel}
            >
              {cancelLabel ?? t("common.cancel")}
            </button>
            <button
              type="button"
              tabIndex={0}
              className={tone === "neutral" ? styles.cancel : styles[tone]}
              disabled={busy || confirmDisabled}
              onClick={() => void confirm()}
            >
              {confirmLabel}
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
