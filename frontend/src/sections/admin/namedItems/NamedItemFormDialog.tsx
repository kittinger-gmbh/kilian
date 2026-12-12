import { useEffect, useId, useRef, useState } from "react";
import { t } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
import { useDialogShell } from "../../../components/useDialogShell";
import { useFormState, type FormResult } from "../../../components/useFormState";
import {
  correctionDirections,
  directionText,
  text,
  type CorrectionDirection,
  type NamedItemConfig,
} from "./namedItemConfig";
import local from "./NamedItems.module.css";
import type { NamedItem } from "./useNamedItems";

/**
 * Outcome of the page's request. `duplicate`: the name is taken; `conflict`: the item changed (the page reloads it and
 * remounts the dialog); `gone`: it no longer exists (the page closes the dialog); `failed`: anything else.
 */
export type FormOutcome =
  | { kind: "saved" }
  | { kind: "duplicate" }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "failed" };

export interface NamedItemFormDialogProps {
  open: boolean;
  config: NamedItemConfig;
  /** Edit mode: the item as the list shows it (its ETag is sent). Undefined in add mode. */
  item?: NamedItem;
  /** Shows the conflict text above the field (set by the page after a 412). */
  conflict?: boolean;
  onClose: () => void;
  onSubmit: (
    name: string,
    item?: NamedItem,
    correctionDirection?: CorrectionDirection,
  ) => Promise<FormOutcome>;
}

type NameError = "required" | "tooLong" | "invalidCharacters" | "duplicate";

const MAX_NAME_LENGTH = 100;

/** The client-side rules of the server (data-model "Validation codes"); empty when the name is valid. */
function validateName(name: string): NameError | null {
  const trimmed = name.trim();
  if (trimmed === "") return "required";
  if (trimmed.length > MAX_NAME_LENGTH) return "tooLong";
  return /\p{Cc}/u.test(trimmed) ? "invalidCharacters" : null;
}

/** Add and rename dialog with the single field Name; mounted only while open. */
export function NamedItemFormDialog({
  open,
  config,
  item,
  conflict = false,
  onClose,
  onSubmit,
}: NamedItemFormDialogProps) {
  const { titleId, dialogProps } = useDialogShell(open, onClose);

  return (
    <dialog {...dialogProps} className={styles.dialog}>
      {open && (
        <NameForm
          config={config}
          item={item}
          conflict={conflict}
          titleId={titleId}
          onCancel={onClose}
          onSubmit={onSubmit}
        />
      )}
    </dialog>
  );
}

interface NameFormProps {
  config: NamedItemConfig;
  item?: NamedItem;
  conflict: boolean;
  titleId: string;
  onCancel: () => void;
  onSubmit: NamedItemFormDialogProps["onSubmit"];
}

function NameForm({ config, item, conflict, titleId, onCancel, onSubmit }: NameFormProps) {
  const [direction, setDirection] = useState<CorrectionDirection>(
    item?.correctionDirection ?? "both",
  );
  const directionName = useId();
  const inputRef = useRef<HTMLInputElement>(null);
  const errorId = useId();
  const { values, setValue, errors, failed, saving, handleSubmit } = useFormState<
    { name: string },
    string,
    "name",
    string
  >({
    initial: { name: item?.name ?? "" },
    validate: ({ name }) => {
      const code = validateName(name);
      return code
        ? { errors: { name: text(config, `error.name.${code}`) } }
        : { errors: {}, input: name };
    },
    // The duplicate text names the trimmed value that was submitted (this render's value).
    mapServerErrors: (serverErrors): { name: string } | null =>
      serverErrors.name
        ? { name: text(config, "error.name.duplicate", { name: values.name.trim() }) }
        : null,
    submit: async (name) =>
      toFormResult(await onSubmit(name, item, config.correctionDirection ? direction : undefined)),
    // The page closes the dialog after a save.
    onSaved: () => undefined,
    focusFirstInvalid: () => inputRef.current?.focus(),
  });

  useEffect(() => {
    inputRef.current?.focus();
  }, []);

  const error = errors.name;

  return (
    <form noValidate onSubmit={(event) => void handleSubmit(event)}>
      <h2 id={titleId} className={styles.title}>
        {text(config, item ? "form.editTitle" : "form.addTitle")}
      </h2>
      {conflict && (
        <p role="alert" className={styles.error}>
          {text(config, "conflict")}
        </p>
      )}
      <div className={styles.field}>
        <label htmlFor={`${titleId}-name`}>{text(config, "form.name")}</label>
        <input
          ref={inputRef}
          id={`${titleId}-name`}
          type="text"
          autoComplete="off"
          value={values.name}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          onChange={(event) => setValue("name", event.target.value)}
        />
        {error && (
          <p id={errorId} className={styles.error}>
            {error}
          </p>
        )}
      </div>
      {config.correctionDirection && (
        <fieldset className={local.choice}>
          <legend>{text(config, "form.correctionDirection")}</legend>
          {correctionDirections.map((value) => (
            <label key={value} className={local.radio}>
              <input
                type="radio"
                name={directionName}
                value={value}
                checked={direction === value}
                onChange={() => setDirection(value)}
              />
              {directionText(value)}
            </label>
          ))}
        </fieldset>
      )}
      {failed && (
        <p role="alert" className={styles.error}>
          {t("common.saveFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
          {text(config, saving ? "form.saving" : "form.save")}
        </button>
        <button type="button" tabIndex={0} onClick={onCancel}>
          {text(config, "form.cancel")}
        </button>
      </div>
    </form>
  );
}

/** Maps the page's outcome onto the shared form flow: a duplicate becomes a field error on `name`. */
function toFormResult(outcome: FormOutcome): FormResult {
  if (outcome.kind === "duplicate") {
    return { kind: "invalid", errors: { name: ["duplicate"] } };
  }
  return outcome;
}
