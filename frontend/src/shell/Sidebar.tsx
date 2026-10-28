import { Children, useEffect, useId, useRef, useState } from "react";
import type { KeyboardEvent, ReactNode } from "react";
import { createPortal } from "react-dom";
import { t } from "../i18n/de";
import { useIsPhone } from "./useIsPhone";
import { VersionLabel } from "./VersionLabel";
import styles from "./Sidebar.module.css";

/**
 * Props:
 * - `children`: the section's actions (links/buttons). Omit or pass nothing when the section has
 *   none; the desktop `aside` then stays empty and the phone button is hidden.
 * - `buttonContainer`: optional element (e.g. a slot in the Header row) the phone "Aktionen
 *   anzeigen" button is portaled into. Without it the button renders where Sidebar is placed.
 *
 * Desktop (>= 768 px): `<aside aria-label="Aktionen">`. Phone: a toggle button plus a native
 * modal `<dialog>` panel from the left (Esc or the close button closes it, focus returns).
 */
interface SidebarProps {
  /** Actions, or a function receiving a callback that closes the phone panel (call it on navigation). */
  children?: ReactNode | ((onNavigate: () => void) => ReactNode);
  buttonContainer?: HTMLElement | null;
}

const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

export function Sidebar({ children, buttonContainer }: SidebarProps) {
  const phone = useIsPhone();
  const [open, setOpen] = useState(false);
  const dialogRef = useRef<HTMLDialogElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const panelId = useId();
  const render = (onNavigate: () => void) =>
    typeof children === "function" ? children(onNavigate) : children;
  const hasActions = Children.toArray(render(() => {})).length > 0;

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      dialog.showModal();
      dialog.querySelector<HTMLElement>("button")?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
    }
  }, [open, phone]);

  const close = () => {
    setOpen(false);
    buttonRef.current?.focus();
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      close();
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

  if (!phone) {
    return (
      <aside className={styles.aside} aria-label={t("sidebar.label")}>
        <div>{render(() => {})}</div>
        <VersionLabel />
      </aside>
    );
  }

  if (!hasActions) {
    return null;
  }

  const button = (
    <button
      ref={buttonRef}
      type="button"
      className={styles.toggle}
      aria-expanded={open}
      aria-controls={panelId}
      onClick={() => setOpen(true)}
    >
      {t("sidebar.open")}
    </button>
  );

  return (
    <>
      {buttonContainer ? createPortal(button, buttonContainer) : button}
      <dialog
        ref={dialogRef}
        id={panelId}
        className={styles.dialog}
        aria-label={t("sidebar.label")}
        onKeyDown={onKeyDown}
        onCancel={(event) => {
          event.preventDefault();
          close();
        }}
        onClose={() => setOpen(false)}
      >
        <button type="button" className={styles.close} onClick={close}>
          {t("sidebar.close")}
        </button>
        <div className={styles.actions}>{render(() => setOpen(false))}</div>
      </dialog>
    </>
  );
}
