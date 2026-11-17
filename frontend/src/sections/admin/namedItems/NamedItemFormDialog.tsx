import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { t } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";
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
const FOCUSABLE =
  'button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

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

  /** Keeps Tab inside the dialog while it is open. */
  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key !== "Tab") return;
    const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(FOCUSABLE));
    const first = items[0];
    const last = items[items.length - 1];
    if (!first || !last) return;
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  };

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        onClose();
      }}
      onClose={() => {
        if (open) onClose();
      }}
    >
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
  const [name, setName] = useState(item?.name ?? "");
  const [direction, setDirection] = useState<CorrectionDirection>(
    item?.correctionDirection ?? "both",
  );
  const directionName = useId();
  const [error, setError] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  const [saving, setSaving] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const mounted = useRef(true);
  const errorId = useId();

  useEffect(() => {
    mounted.current = true;
    inputRef.current?.focus();
    return () => {
      mounted.current = false;
    };
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) return;
    setFailed(false);
    const code = validateName(name);
    if (code) {
      setError(text(config, `error.name.${code}`));
      queueMicrotask(() => inputRef.current?.focus());
      return;
    }
    setError(null);
    setSaving(true);
    let outcome: FormOutcome;
    try {
      outcome = await onSubmit(name, item, config.correctionDirection ? direction : undefined);
    } catch {
      outcome = { kind: "failed" };
    }
    if (!mounted.current) return;
    setSaving(false);
    if (outcome.kind === "duplicate") {
      setError(text(config, "error.name.duplicate", { name: name.trim() }));
      queueMicrotask(() => inputRef.current?.focus());
    } else if (outcome.kind === "failed") {
      setFailed(true);
    }
    // saved, conflict and gone are handled by the page (it closes the dialog or remounts this form).
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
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
          value={name}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
          onChange={(event) => setName(event.target.value)}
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
