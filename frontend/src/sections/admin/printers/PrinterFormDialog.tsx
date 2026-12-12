import { useEffect, useId, useRef } from "react";
import { t, type MessageKey } from "../../../i18n/de";
import { SearchableSelect } from "../../../components/SearchableSelect";
import styles from "../../../components/FormDialog.module.css";
import { useFormState } from "../../../components/useFormState";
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
  const nameRef = useRef<HTMLInputElement>(null);
  const nameErrorId = useId();
  const nameHintId = useId();
  const modelLabelId = useId();
  const modelHintId = useId();
  const { values, setValue, errors, failed, saving, handleSubmit } = useFormState<
    { name: string },
    PrinterInput,
    "name",
    MessageKey
  >({
    initial: { name: initialName ?? "" },
    validate: ({ name }) => {
      const trimmed = name.trim();
      if (trimmed === "") {
        return { errors: { name: "printers.error.name.required" } };
      }
      if (trimmed.length > MAX_NAME_LENGTH) {
        return { errors: { name: "printers.error.name.tooLong" } };
      }
      return { errors: {}, input: { name: trimmed, model: PRINTER_MODEL } };
    },
    mapServerErrors: (serverErrors) => {
      const code = (serverErrors.name ?? []).find((c) => `name:${c}` in SERVER_ERRORS);
      return code ? { name: SERVER_ERRORS[`name:${code}`]! } : null;
    },
    submit: async (input) => {
      const result = await onSubmit(input);
      if (result.kind === "invalid" || result.kind === "failed") {
        return result;
      }
      // Saved, conflict and gone all end the dialog through the caller.
      onDone(result);
      return { kind: "saved" };
    },
    onSaved: () => undefined,
    focusFirstInvalid: () => nameRef.current?.focus(),
  });
  const errorKey = errors.name;

  useEffect(() => {
    nameRef.current?.focus();
  }, []);

  return (
    <form noValidate onSubmit={(event) => void handleSubmit(event)}>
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
          value={values.name}
          aria-invalid={errorKey ? true : undefined}
          aria-describedby={errorKey ? `${nameHintId} ${nameErrorId}` : nameHintId}
          onChange={(event) => setValue("name", event.target.value)}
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
