import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import styles from "../../../components/FormDialog.module.css";
import { t, type MessageKey } from "../../../i18n/de";
import type { CardTerminalWriteResult } from "./useCardTerminals";

export interface RenameCardTerminalDialogProps {
  open: boolean;
  /** The current name, shown when the dialog opens. */
  name: string;
  onCancel: () => void;
  /** Renames the terminal; the dialog stays open on `invalid` and `failed` only. */
  onSubmit: (name: string) => Promise<CardTerminalWriteResult>;
  /** Saved, conflict, gone or refused: the caller closes the dialog and shows the outcome. */
  onDone: (result: Exclude<CardTerminalWriteResult, { kind: "invalid" | "failed" }>) => void;
}

/** "Kartenterminal umbenennen": one field, the name (required). A duplicate is an error at the field. */
export function RenameCardTerminalDialog({
  open,
  name,
  onCancel,
  onSubmit,
  onDone,
}: RenameCardTerminalDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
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
        onCancel();
      }}
    >
      {open && (
        <RenameForm
          name={name}
          titleId={titleId}
          onCancel={onCancel}
          onSubmit={onSubmit}
          onDone={onDone}
        />
      )}
    </dialog>
  );
}

function RenameForm({
  name: initial,
  titleId,
  onCancel,
  onSubmit,
  onDone,
}: Omit<RenameCardTerminalDialogProps, "open"> & { titleId: string }) {
  const [name, setName] = useState(initial);
  const [error, setError] = useState<MessageKey | null>(null);
  const [saving, setSaving] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const errorId = useId();

  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) return;
    const trimmed = name.trim();
    if (trimmed === "") {
      setError("cardTerminals.error.name.required");
      inputRef.current?.focus();
      return;
    }
    setError(null);
    setSaving(true);
    let result: CardTerminalWriteResult;
    try {
      result = await onSubmit(trimmed);
    } catch {
      result = { kind: "failed" };
    }
    setSaving(false);
    if (result.kind === "invalid") {
      if (result.errors.name?.includes("duplicate")) {
        setError("cardTerminals.error.name.duplicate");
        inputRef.current?.focus();
      } else {
        setError("common.saveFailed");
      }
    } else if (result.kind === "failed") {
      setError("common.saveFailed");
    } else {
      onDone(result);
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t("cardTerminals.rename.title")}
      </h2>
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("cardTerminals.field.name")}</label>
        <input
          ref={inputRef}
          id={`${titleId}-name`}
          type="text"
          autoComplete="off"
          value={name}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          onChange={(event) => setName(event.target.value)}
        />
        {error && (
          <p id={errorId} className={styles.error}>
            {t(error)}
          </p>
        )}
      </div>
      <div className={styles.actions}>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t("cardTerminals.rename.save")}
        </button>
      </div>
    </form>
  );
}
