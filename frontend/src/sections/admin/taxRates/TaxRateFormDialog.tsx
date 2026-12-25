import { useId, useRef } from "react";
import { parseDecimal } from "../../../components/decimal";
import { SearchableSelect } from "../../../components/SearchableSelect";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
import { useDialogShell } from "../../../components/useDialogShell";
import { useFormState } from "../../../components/useFormState";
import { RKSV_OPTIONS, rksvLabel, type RksvCategory } from "./rksv";

export interface TaxRateInput {
  percentage: number;
  /** The RKSV category (feature 012); `null` when none is chosen. The server requires one once a register is in operation. */
  rksvCategory: RksvCategory | null;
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
type RksvErrorKey = Extract<MessageKey, `taxRates.error.rksvCategory.${string}`>;
type FieldErrors = { percentage?: ErrorKey; rksvCategory?: RksvErrorKey };
type Draft = { percentage: string; rksvCategory: RksvCategory | null };

/** Mirrors the server: 0 to 100, at most two decimals, "," or "." as separator. */
function validate(draft: Draft): { errors: FieldErrors; input?: TaxRateInput } {
  const text = draft.percentage;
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
  return { errors: {}, input: { percentage: parsed.value, rksvCategory: draft.rksvCategory } };
}

function mapServerErrors(errors: Record<string, string[]>): FieldErrors | null {
  const code = errors.percentage?.find((c) => (SERVER_CODES as readonly string[]).includes(c));
  const rksvCode = errors.rksvCategory?.find((c) => c === "required" || c === "invalidValue");
  if (!code && !rksvCode) return null;
  return {
    ...(code ? { percentage: `taxRates.error.percentage.${code}` as ErrorKey } : {}),
    ...(rksvCode
      ? { rksvCategory: `taxRates.error.rksvCategory.${rksvCode}` as RksvErrorKey }
      : {}),
  };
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
  const rksvId = `${titleId}-rksv`;
  const rksvLabelId = useId();
  const rksvHintId = useId();
  const rksvErrorId = useId();
  const { values, setValue, clearError, errors, failed, saving, handleSubmit } = useFormState<
    Draft,
    TaxRateInput,
    "percentage" | "rksvCategory",
    ErrorKey | RksvErrorKey
  >({
    initial: { percentage: "", rksvCategory: null },
    validate,
    mapServerErrors,
    submit: onSubmit,
    onSaved: onCancel,
    focusFirstInvalid: (found) =>
      found.percentage ? inputRef.current?.focus() : document.getElementById(rksvId)?.focus(),
  });
  const error = errors.percentage as ErrorKey | undefined;
  const rksvError = errors.rksvCategory as RksvErrorKey | undefined;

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
      <div className={styles.field}>
        <label id={rksvLabelId} htmlFor={rksvId}>
          {t("taxRates.form.rksvCategory")}
        </label>
        <SearchableSelect
          id={rksvId}
          label={t("taxRates.form.rksvCategory")}
          labelledBy={rksvLabelId}
          placeholder={t("taxRates.form.rksvCategoryChoose")}
          value={values.rksvCategory ?? ""}
          invalid={rksvError !== undefined}
          describedBy={rksvError ? `${rksvHintId} ${rksvErrorId}` : rksvHintId}
          options={RKSV_OPTIONS.map(({ value, letter }) => ({ value, label: rksvLabel(letter) }))}
          onChange={(value) => {
            setValue(
              "rksvCategory",
              RKSV_OPTIONS.find((option) => option.value === value)?.value ?? null,
            );
            clearError("rksvCategory");
          }}
        />
        <p id={rksvHintId} className={styles.hint}>
          {t("taxRates.form.rksvCategoryHint")}
        </p>
        {rksvError && (
          <p id={rksvErrorId} className={styles.error}>
            {t(rksvError)}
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
