import { useId, useRef } from "react";
import { parseDecimal } from "../../../components/decimal";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
import { useDialogShell } from "../../../components/useDialogShell";
import { useFormState } from "../../../components/useFormState";

export interface TaxRateInput {
  percentage: number;
}

/**
 * Outcome of the page's API call. `invalid` carries the server's field errors (field name -> codes);
 * `failed` is any other failure (network, unexpected status) and shows `common.saveFailed`.
 */
export type TaxRateSubmitResult =
  { kind: "saved" } | { kind: "invalid"; errors: Record<string, string[]> } | { kind: "failed" };

export interface TaxRateFormDialogProps {
  open: boolean;
  /** Called on cancel/Esc and after a successful save. */
  onClose: () => void;
  onSubmit: (input: TaxRateInput) => Promise<TaxRateSubmitResult>;
}

const SERVER_CODES = ["required", "format", "outOfRange", "tooManyDecimals", "duplicate"] as const;

type ErrorKey = Extract<MessageKey, `taxRates.error.percentage.${string}`>;
type FieldErrors = { percentage?: ErrorKey };

/** Mirrors the server: 0 to 100, at most two decimals, "," or "." as separator. */
function validate(text: string): { errors: FieldErrors; input?: TaxRateInput } {
  if (text.trim() === "") {
    return { errors: { percentage: "taxRates.error.percentage.required" } };
  }
  const parsed = parseDecimal(text);
  if (parsed === null) {
    return { errors: { percentage: "taxRates.error.percentage.format" } };
  }
  if (parsed.decimals > 2) {
    return { errors: { percentage: "taxRates.error.percentage.tooManyDecimals" } };
  }
  if (parsed.value > 100) {
    return { errors: { percentage: "taxRates.error.percentage.outOfRange" } };
  }
  return { errors: {}, input: { percentage: parsed.value } };
}

function mapServerErrors(errors: Record<string, string[]>): FieldErrors | null {
  const code = errors.percentage?.find((c) => (SERVER_CODES as readonly string[]).includes(c));
  return code ? { percentage: `taxRates.error.percentage.${code}` as ErrorKey } : null;
}

/** Native `<dialog>` for adding a tax rate (there is no edit mode: tax rates are never changed). */
export function TaxRateFormDialog({ open, onClose, onSubmit }: TaxRateFormDialogProps) {
  const { titleId, dialogProps } = useDialogShell(open, onClose);

  return (
    <dialog {...dialogProps} className={styles.dialog}>
      {open && <TaxRateForm titleId={titleId} onCancel={onClose} onSubmit={onSubmit} />}
    </dialog>
  );
}

interface TaxRateFormProps {
  titleId: string;
  onCancel: () => void;
  onSubmit: (input: TaxRateInput) => Promise<TaxRateSubmitResult>;
}

/** Mounted only while the dialog is open, so every opening starts empty. */
function TaxRateForm({ titleId, onCancel, onSubmit }: TaxRateFormProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const errorId = useId();
  const hintId = useId();
  const { values, setValue, errors, failed, saving, handleSubmit } = useFormState<
    { percentage: string },
    TaxRateInput,
    "percentage",
    ErrorKey
  >({
    initial: { percentage: "" },
    validate: (v) => validate(v.percentage),
    mapServerErrors,
    submit: onSubmit,
    onSaved: onCancel,
    focusFirstInvalid: () => inputRef.current?.focus(),
  });
  const error = errors.percentage;

  return (
    <form noValidate onSubmit={(event) => void handleSubmit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t("taxRates.form.addTitle")}
      </h2>
      <div className={styles.field}>
        <label htmlFor={`${titleId}-percentage`}>{t("taxRates.form.percentage")}</label>
        <input
          ref={inputRef}
          id={`${titleId}-percentage`}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={values.percentage}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${hintId} ${errorId}` : hintId}
          onChange={(event) => setValue("percentage", event.target.value)}
        />
        <p id={hintId} className={styles.hint}>
          {t("taxRates.form.percentageHint")}
        </p>
        {error && (
          <p id={errorId} className={styles.error}>
            {t(error)}
          </p>
        )}
      </div>
      {failed && (
        <p role="alert" className={styles.error}>
          {t("common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {t(saving ? "taxRates.form.saving" : "taxRates.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
