import { useEffect, useId, useRef, useState } from "react";
import type { KeyboardEvent } from "react";
import { t } from "../i18n/de";
import { MainNav } from "./MainNav";
import { UserMenu } from "./UserMenu";
import { VersionLabel } from "./VersionLabel";
import styles from "./PhoneMenu.module.css";

interface PhoneMenuProps {
  displayName: string;
  onSignOut: () => void;
}

const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

/** Phone only: burger button plus a modal `<dialog>` with the section links and the user menu. */
export function PhoneMenu({ displayName, onSignOut }: PhoneMenuProps) {
  const [open, setOpen] = useState(false);
  const dialogRef = useRef<HTMLDialogElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const panelId = useId();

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
  }, [open]);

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

  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        tabIndex={0}
        className={styles.burger}
        aria-label={t("menu.open")}
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen(true)}
      >
        <svg aria-hidden="true" viewBox="0 0 24 24" width="24" height="24" focusable="false">
          <path d="M3 6h18M3 12h18M3 18h18" stroke="currentColor" strokeWidth="2" fill="none" />
        </svg>
      </button>
      <dialog
        ref={dialogRef}
        id={panelId}
        className={styles.dialog}
        aria-label={t("menu.label")}
        onKeyDown={onKeyDown}
        onCancel={(event) => {
          event.preventDefault();
          close();
        }}
        onClose={() => setOpen(false)}
      >
        <button type="button" tabIndex={0} className={styles.close} onClick={close}>
          {t("menu.close")}
        </button>
        {open && (
          <div className={styles.content}>
            <MainNav variant="menu" onNavigate={close} />
            <div className={styles.bottom}>
              <VersionLabel />
              <UserMenu variant="stacked" displayName={displayName} onSignOut={onSignOut} />
            </div>
          </div>
        )}
      </dialog>
    </>
  );
}
