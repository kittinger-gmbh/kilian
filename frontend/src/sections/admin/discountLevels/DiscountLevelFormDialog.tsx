import { useEffect, useId, useRef } from "react";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
import { ViewState } from "../../../components/ViewState";
import { useDialogShell, useEditLoader } from "../../../components/useDialogShell";
import { useFormState } from "../../../components/useFormState";
import { parsePercent } from "./discountLevelFormat";
import type { DiscountLevelDetails, DiscountLevelInput, SubmitResult } from "./useDiscountLevels";

export type { DiscountLevelInput, SubmitResult };

export interface DiscountLevelFormDialogProps {
  open: boolean;
  mode: "add" | "edit";
  /** Edit mode: the level to edit. */
  levelId?: string;
  /** Called on cancel/Esc, after a successful save and when the level is gone. */
  onClose: () => void;
  /** `etag` is passed in edit mode (sent as If-Match). */
  onSubmit: (input: DiscountLevelInput, etag?: string) => Promise<SubmitResult>;
  /** Edit mode: reads the level; rejects with NotFoundError when it is gone. */
  loadLevel?: (id: string) => Promise<DiscountLevelDetails>;
  /** Edit mode: the level does not exist any more (called before `onClose`). */
  onGone?: () => void;
}

type FieldKey = "name" | "percent";
type FieldErrors = Partial<Record<FieldKey, MessageKey>>;
interface FormValues {
  name: string;
  percentText: string;
}

const MAX_NAME_LENGTH = 100;
const SERVER_FIELDS: Record<string, FieldKey> = { name: "name", percent: "percent" };
const FIELD_ERROR_KEYS: Record<FieldKey, readonly string[]> = {
  name: ["required", "tooLong", "duplicate"],
  percent: ["required", "outOfRange", "tooManyDecimals"],
};

/** The percentage as it is typed in the field: German decimal comma, no trailing zeros. */
export function percentText(value: number): string {
  return value.toLocaleString("de-DE", { maximumFractionDigits: 2 });
}

function validate(
  name: string,
  percentValue: string,
): { errors: FieldErrors; input?: DiscountLevelInput } {
  const errors: FieldErrors = {};
  const trimmedName = name.trim();
  if (trimmedName === "") {
    errors.name = "discountLevels.error.name.required";
  } else if (trimmedName.length > MAX_NAME_LENGTH) {
    errors.name = "discountLevels.error.name.tooLong";
  }
  const percent = parsePercent(percentValue);
  if (percent === null) {
    errors.percent = "discountLevels.error.percent.required";
  } else if (/[.,]\d{3,}$/.test(percentValue.trim())) {
    errors.percent = "discountLevels.error.percent.tooManyDecimals";
  } else if (percent < 0 || percent > 100) {
    errors.percent = "discountLevels.error.percent.outOfRange";
  }
  if (errors.name || errors.percent || percent === null) {
    return { errors };
  }
  return { errors, input: { name: trimmedName, percent } };
}

function mapServerErrors(serverErrors: Record<string, string[]>): FieldErrors | null {
  const errors: FieldErrors = {};
  for (const [field, codes] of Object.entries(serverErrors)) {
    const key = SERVER_FIELDS[field];
    const code = codes.find((c) => key && FIELD_ERROR_KEYS[key].includes(c));
    if (key && code) {
      errors[key] = `discountLevels.error.${key}.${code}` as MessageKey;
    }
  }
  return Object.keys(errors).length > 0 ? errors : null;
}

/** Native dialog for adding a level ("Neue Rabattstufe") or editing name and percentage. */
export function DiscountLevelFormDialog({
  open,
  mode,
  levelId,
  onClose,
  onSubmit,
  loadLevel,
  onGone,
}: DiscountLevelFormDialogProps) {
  const { titleId, dialogProps } = useDialogShell(open, onClose);

  return (
    <dialog {...dialogProps} className={styles.dialog}>
      {open &&
        (mode === "edit" && levelId !== undefined && loadLevel ? (
          <EditDiscountLevel
            levelId={levelId}
            titleId={titleId}
            onClose={onClose}
            onSubmit={onSubmit}
            loadLevel={loadLevel}
            onGone={onGone}
          />
        ) : (
          <DiscountLevelForm
            mode="add"
            titleId={titleId}
            onCancel={onClose}
            onSubmit={onSubmit}
            onSaved={onClose}
          />
        ))}
    </dialog>
  );
}

interface EditDiscountLevelProps {
  levelId: string;
  titleId: string;
  onClose: () => void;
  onSubmit: (input: DiscountLevelInput, etag?: string) => Promise<SubmitResult>;
  loadLevel: (id: string) => Promise<DiscountLevelDetails>;
  onGone?: () => void;
}

/** Edit mode: loads the level, then renders the form; a 412 re-reads it and shows the current values. */
function EditDiscountLevel({
  levelId,
  titleId,
  onClose,
  onSubmit,
  loadLevel,
  onGone,
}: EditDiscountLevelProps) {
  const { loaded, loadFailed, afterSubmit } = useEditLoader({
    id: levelId,
    load: loadLevel,
    onGone,
    onClose,
  });

  if (!loaded) {
    return (
      <div>
        <h2 id={titleId} className={styles.title}>
          {t("discountLevels.form.editTitle")}
        </h2>
        {loadFailed ? (
          <ViewState kind="error" alert text={t("error.network.body")} />
        ) : (
          <ViewState kind="loading" />
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={onClose}>
            {t("common.cancel")}
          </button>
        </div>
      </div>
    );
  }

  const { data: details, version, conflict } = loaded;

  const submit = async (input: DiscountLevelInput): Promise<SubmitResult> =>
    afterSubmit(await onSubmit(input, details.etag), loaded);

  return (
    <DiscountLevelForm
      mode="edit"
      version={version}
      titleId={titleId}
      onCancel={onClose}
      onSubmit={submit}
      onSaved={onClose}
      initial={{ name: details.level.name, percentText: percentText(details.level.percent) }}
      initialConflict={conflict}
    />
  );
}

interface DiscountLevelFormProps {
  mode: "add" | "edit";
  titleId: string;
  onCancel: () => void;
  onSubmit: (input: DiscountLevelInput) => Promise<SubmitResult>;
  onSaved: () => void;
  initial?: { name: string; percentText: string };
  /** Edit mode: when it changes, the fields are replaced by `initial` (after a 412 re-read). */
  version?: number;
  /** Shows `discountLevels.conflict` above the fields until the next save. */
  initialConflict?: boolean;
}

/** Mounted only while the dialog is open, so every opening starts with empty (add) or loaded fields. */
function DiscountLevelForm({
  mode,
  titleId,
  onCancel,
  onSubmit,
  onSaved,
  initial,
  version = 0,
  initialConflict = false,
}: DiscountLevelFormProps) {
  const nameRef = useRef<HTMLInputElement>(null);
  const percentRef = useRef<HTMLInputElement>(null);
  const nameErrorId = useId();
  const percentErrorId = useId();
  const percentHintId = useId();
  const { values, setValue, errors, failed, conflict, saving, handleSubmit } = useFormState<
    FormValues,
    DiscountLevelInput,
    FieldKey,
    MessageKey
  >({
    initial: { name: initial?.name ?? "", percentText: initial?.percentText ?? "" },
    version,
    initialConflict,
    validate: (v) => validate(v.name, v.percentText),
    mapServerErrors,
    submit: onSubmit,
    onSaved,
    focusFirstInvalid: (found) => (found.name ? nameRef.current : percentRef.current)?.focus(),
  });

  // Edit mode mounts after the dialog has opened (and remembered its opener); add mode is focused
  // by the dialog itself.
  useEffect(() => {
    if (mode === "edit") {
      nameRef.current?.focus();
    }
  }, [mode, version]);

  return (
    <form noValidate onSubmit={(event) => void handleSubmit(event)}>
      <h2 id={titleId} className={styles.title}>
        {t(mode === "add" ? "discountLevels.form.addTitle" : "discountLevels.form.editTitle")}
      </h2>
      {conflict && (
        <p role="alert" className={styles.error}>
          {t("discountLevels.conflict")}
        </p>
      )}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{t("discountLevels.form.name")}</label>
        <input
          ref={nameRef}
          id={`${titleId}-name`}
          type="text"
          autoComplete="off"
          value={values.name}
          aria-invalid={errors.name ? true : undefined}
          aria-describedby={errors.name ? nameErrorId : undefined}
          onChange={(event) => setValue("name", event.target.value)}
        />
        {errors.name && (
          <p id={nameErrorId} className={styles.error}>
            {t(errors.name)}
          </p>
        )}
      </div>
      <div className={styles.field}>
        <label htmlFor={`${titleId}-percent`}>{t("discountLevels.form.percent")}</label>
        <input
          ref={percentRef}
          id={`${titleId}-percent`}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={values.percentText}
          aria-invalid={errors.percent ? true : undefined}
          aria-describedby={errors.percent ? `${percentHintId} ${percentErrorId}` : percentHintId}
          onChange={(event) => setValue("percentText", event.target.value)}
        />
        <p id={percentHintId} className={styles.hint}>
          {t("discountLevels.form.percentHint")}
        </p>
        {errors.percent && (
          <p id={percentErrorId} className={styles.error}>
            {t(errors.percent)}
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
          {t(saving ? "discountLevels.form.saving" : "discountLevels.form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {t("common.cancel")}
        </button>
      </div>
    </form>
  );
}
