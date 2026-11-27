import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { t, type MessageKey } from "../../../i18n/de";
import { SearchableSelect } from "../../../components/SearchableSelect";
import styles from "../../../components/FormDialog.module.css";
import type { PrinterInput, PrinterWriteResult } from "./usePrintersAdmin";

/** The only model of this release (LW450, Dymo LabelWriter 450). */
export const PRINTER_MODEL = "LW450";
const MAX_NAME_LENGTH = 60;

export interface PrinterFormDialogProps {
  open: boolean;
  mode: "add" | "rename";
  /** Rename: the current name of the printer. */
  name?: string;
  onCancel: () => void;
  /** Sends the write; the dialog stays open on `invalid` and `failed` only. */
  onSubmit: (input: PrinterInput) => Promise<PrinterWriteResult>;
  /** Saved, conflict or gone: the caller closes the dialog and shows the outcome. */
  onDone: (result: Exclude<PrinterWriteResult, { kind: "invalid" | "failed" }>) => void;
}

const SERVER_ERRORS: Record<string, MessageKey> = {
  "name:required": "printers.error.name.required",
  "name:tooLong": "printers.error.name.tooLong",
  "name:duplicate": "printers.error.name.duplicate",
};

/** Create and rename dialog (ui-routes.md "Create / rename dialog"): name, the model (locked when renaming). */
export function PrinterFormDialog({
  open,
  mode,
  name,
  onCancel,
  onSubmit,
  onDone,
}: PrinterFormDialogProps) {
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
        <PrinterForm
          mode={mode}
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

function PrinterForm({
  mode,
  name: initialName,
  titleId,
  onCancel,
  onSubmit,
  onDone,
}: Pick<PrinterFormDialogProps, "mode" | "name" | "onCancel" | "onSubmit" | "onDone"> & {
  titleId: string;
}) {
  const [name, setName] = useState(initialName ?? "");
  const [errorKey, setErrorKey] = useState<MessageKey | null>(null);
  const [failed, setFailed] = useState(false);
  const [saving, setSaving] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);
  const nameErrorId = useId();
  const nameHintId = useId();
  const modelLabelId = useId();
  const modelHintId = useId();

  useEffect(() => {
    nameRef.current?.focus();
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) return;
    const trimmed = name.trim();
    setFailed(false);
    if (trimmed === "") {
      setErrorKey("printers.error.name.required");
      nameRef.current?.focus();
      return;
    }
    if (trimmed.length > MAX_NAME_LENGTH) {
      setErrorKey("printers.error.name.tooLong");
      nameRef.current?.focus();
      return;
    }
    setErrorKey(null);
    setSaving(true);
    let result: PrinterWriteResult;
    try {
      result = await onSubmit({ name: trimmed, model: PRINTER_MODEL });
    } catch {
      result = { kind: "failed" };
    }
    setSaving(false);
    if (result.kind === "invalid") {
      const code = (result.errors.name ?? []).find((c) => `name:${c}` in SERVER_ERRORS);
      if (code) {
        setErrorKey(SERVER_ERRORS[`name:${code}`]!);
        nameRef.current?.focus();
      } else {
        setFailed(true);
      }
      return;
    }
    if (result.kind === "failed") {
      setFailed(true);
      return;
    }
    onDone(result);
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
      <h2 id={titleId} className={styles.title}>
        {mode === "add" ? t("printers.dialog.create.title") : t("printers.dialog.rename.title")}
      </h2>
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("printers.field.name")}</label>
        <input
          ref={nameRef}
          id={`${titleId}-name`}
          type="text"
          autoComplete="off"
          value={name}
          aria-invalid={errorKey ? true : undefined}
          aria-describedby={errorKey ? `${nameHintId} ${nameErrorId}` : nameHintId}
          onChange={(event) => setName(event.target.value)}
        />
        <p id={nameHintId} className={styles.hint}>
          {t("printers.field.name.max")}
        </p>
        {errorKey && (
          <p id={nameErrorId} className={styles.error}>
            {t(errorKey)}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label id={modelLabelId}>{t("printers.field.model")}</label>
        <SearchableSelect
          label={t("printers.field.model")}
          labelledBy={modelLabelId}
          describedBy={mode === "rename" ? modelHintId : undefined}
          value={PRINTER_MODEL}
          onChange={() => undefined}
          options={[{ value: PRINTER_MODEL, label: t("printers.field.model.option") }]}
          disabled={mode === "rename"}
        />
        {mode === "rename" && (
          <p id={modelHintId} className={styles.hint}>
            {t("printers.field.model.locked")}
          </p>
        )}
      </div>
      <p className={styles.hint}>{t("printers.field.typeLine")}</p>
      {failed && (
        <p role="alert" className={styles.error}>
          {t("printers.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button tabIndex={0} type="submit" className={styles.primary} disabled={saving}>
          {t("printers.action.save")}
        </button>
        <button tabIndex={0} type="button" onClick={onCancel}>
          {t("printers.action.cancel")}
        </button>
      </div>
    </form>
  );
}
