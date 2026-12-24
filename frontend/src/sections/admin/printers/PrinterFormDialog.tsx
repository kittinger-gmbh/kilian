import { useEffect, useId, useRef } from "react";
import { t, type MessageKey } from "../../../i18n/de";
import { SearchableSelect } from "../../../components/SearchableSelect";
import styles from "../../../components/FormDialog.module.css";
import { useFormState } from "../../../components/useFormState";
import type { PrinterInput, PrinterWriteResult } from "./usePrintersAdmin";
import type { PrinterModel, PrinterType } from "../../printers/types";

/** The default model of a new printer (LW450, Dymo LabelWriter 450). */
export const PRINTER_MODEL: PrinterModel = "LW450";
const MAX_NAME_LENGTH = 60;

/** The models offered on create: the label printer LW450 and the receipt printer TSP143 (feature 012). */
const MODEL_OPTIONS: readonly { value: PrinterModel; label: MessageKey }[] = [
  { value: "LW450", label: "printers.field.model.option" },
  { value: "TSP143", label: "printers.field.model.tsp" },
];

/** The type a model belongs to: the TSP143 is a receipt printer (Bondrucker), the LW450 a label printer. */
export function printerTypeOfModel(model: PrinterModel): PrinterType {
  return model === "TSP143" ? "receipt" : "label";
}

export interface PrinterFormDialogProps {
  open: boolean;
  mode: "add" | "rename";
  /** Rename: the current name of the printer. */
  name?: string;
  /** Rename: the model of the printer, which cannot change (feature 012: "TSP143" is a receipt printer). */
  model?: PrinterModel;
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
  model,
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
          model={model}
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
  model: initialModel,
  titleId,
  onCancel,
  onSubmit,
  onDone,
}: Pick<PrinterFormDialogProps, "mode" | "name" | "model" | "onCancel" | "onSubmit" | "onDone"> & {
  titleId: string;
}) {
  const nameRef = useRef<HTMLInputElement>(null);
  const nameErrorId = useId();
  const nameHintId = useId();
  const modelLabelId = useId();
  const modelHintId = useId();
  const { values, setValue, errors, failed, saving, handleSubmit } = useFormState<
    { name: string; model: PrinterModel },
    PrinterInput,
    "name",
    MessageKey
  >({
    initial: { name: initialName ?? "", model: initialModel ?? PRINTER_MODEL },
    validate: ({ name, model }) => {
      const trimmed = name.trim();
      if (trimmed === "") {
        return { errors: { name: "printers.error.name.required" } };
      }
      if (trimmed.length > MAX_NAME_LENGTH) {
        return { errors: { name: "printers.error.name.tooLong" } };
      }
      return { errors: {}, input: { name: trimmed, model } };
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
          value={values.model}
          onChange={(value) => setValue("model", value as PrinterModel)}
          options={MODEL_OPTIONS.map((option) => ({ value: option.value, label: t(option.label) }))}
          disabled={mode === "rename"}
        />
        {mode === "rename" && (
          <p id={modelHintId} className={styles.hint}>
            {t("printers.field.model.locked")}
          </p>
        )}
      </div>
      <p className={styles.hint}>
        {t(
          printerTypeOfModel(values.model) === "receipt"
            ? "printers.field.typeLine.receipt"
            : "printers.field.typeLine",
        )}
      </p>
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
