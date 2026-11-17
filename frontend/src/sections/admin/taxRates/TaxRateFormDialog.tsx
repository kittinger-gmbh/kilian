import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { parseDecimal } from "../../../components/decimal";
import { t, type MessageKey } from "../../../i18n/de";
import styles from "../../../components/FormDialog.module.css";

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
const FOCUSABLE =
  'a[href], button:not([disabled]), input, select, textarea, [tabindex]:not([tabindex="-1"])';

type ErrorKey = Extract<MessageKey, `taxRates.error.percentage.${string}`>;

/** Mirrors the server: 0 to 100, at most two decimals, "," or "." as separator. */
function validate(text: string): { error?: ErrorKey; input?: TaxRateInput } {
  if (text.trim() === "") {
    return { error: "taxRates.error.percentage.required" };
  }
  const parsed = parseDecimal(text);
  if (parsed === null) {
    return { error: "taxRates.error.percentage.format" };
  }
  if (parsed.decimals > 2) {
    return { error: "taxRates.error.percentage.tooManyDecimals" };
  }
  if (parsed.value > 100) {
    return { error: "taxRates.error.percentage.outOfRange" };
  }
  return { input: { percentage: parsed.value } };
}

function serverError(errors: Record<string, string[]>): ErrorKey | null {
  const code = errors.percentage?.find((c) => (SERVER_CODES as readonly string[]).includes(c));
  return code ? (`taxRates.error.percentage.${code}` as ErrorKey) : null;
}

/** Native `<dialog>` for adding a tax rate (there is no edit mode: tax rates are never changed). */
export function TaxRateFormDialog({ open, onClose, onSubmit }: TaxRateFormDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const titleId = useId();

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      dialog.querySelector<HTMLElement>("input")?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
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
        if (open) {
          onClose();
        }
      }}
    >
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
  const [text, setText] = useState("");
  const [error, setError] = useState<ErrorKey | null>(null);
  const [failed, setFailed] = useState(false);
  const [saving, setSaving] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);
  const mounted = useRef(true);
  const errorId = useId();
  const hintId = useId();

  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (saving) {
      return;
    }
    setFailed(false);
    const { error: clientError, input } = validate(text);
    setError(clientError ?? null);
    if (!input) {
      // Wait for aria-invalid to render before moving focus.
      queueMicrotask(() => inputRef.current?.focus());
      return;
    }
    setSaving(true);
    let result: TaxRateSubmitResult;
    try {
      result = await onSubmit(input);
    } catch {
      result = { kind: "failed" };
    }
    if (!mounted.current) {
      return;
    }
    setSaving(false);
    if (result.kind === "saved") {
      onCancel();
      return;
    }
    const fromServer = result.kind === "invalid" ? serverError(result.errors) : null;
    if (fromServer) {
      setError(fromServer);
      queueMicrotask(() => inputRef.current?.focus());
    } else {
      setFailed(true);
    }
  };

  return (
    <form noValidate onSubmit={(event) => void submit(event)}>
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
          value={text}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? `${hintId} ${errorId}` : hintId}
          onChange={(event) => setText(event.target.value)}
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
