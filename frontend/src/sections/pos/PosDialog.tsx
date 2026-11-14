import { useEffect, useId, useRef, type KeyboardEvent, type ReactNode } from "react";
import styles from "./PosDialog.module.css";

export interface PosDialogProps {
  /** The dialog is mounted by the caller only while it is shown; it opens on mount. */
  title: string;
  children: ReactNode;
  /** The buttons; the first one takes the focus (the safe choice). */
  actions: ReactNode;
  /** Escape. */
  onDismiss: () => void;
}

const FOCUSABLE = "button:not([disabled])";

/** A modal dialog with title, text and buttons (design guidelines section 5); role `dialog`, focus trapped, focus returned. */
export function PosDialog({ title, children, actions, onDismiss }: PosDialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const bodyId = useId();

  useEffect(() => {
    const dialog = ref.current;
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    dialog?.showModal();
    dialog?.querySelector<HTMLElement>(FOCUSABLE)?.focus();
    return () => {
      dialog?.close();
      opener?.focus();
    };
  }, []);

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      onDismiss();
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

  return (
    <dialog
      ref={ref}
      className={styles.dialog}
      aria-labelledby={titleId}
      aria-describedby={bodyId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        onDismiss();
      }}
    >
      <h2 id={titleId} className={styles.title}>
        {title}
      </h2>
      <div id={bodyId} className={styles.body}>
        {children}
      </div>
      <div className={styles.actions}>{actions}</div>
    </dialog>
  );
}
