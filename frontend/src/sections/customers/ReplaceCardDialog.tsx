import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { t, type MessageKey } from "../../i18n/de";
import styles from "../../components/FormDialog.module.css";
import { cardNumberProblem } from "./cardNumber";
import type { CustomerActionResult } from "./useCustomers";

export interface ReplaceCardDialogProps {
  /** Cancel or Esc. */
  onCancel: () => void;
  /** `null` asks for a generated number; a typed number is sent as given (spaces and hyphens are ignored). */
  onSubmit: (cardNumber: string | null) => Promise<CustomerActionResult>;
}

const PROBLEM_KEYS: Record<string, MessageKey> = {
  invalidFormat: "articles.ean.error.format",
  invalidLength: "articles.ean.error.length",
  invalidCheckDigit: "customers.error.cardNumber.checkDigit",
  outOfRange: "customers.error.cardNumber.range",
};

/**
 * Admin dialog "Karte ersetzen" (`customers.manage`): a lost card gets a new number. The field left empty means the
 * number is generated. A taken number keeps the dialog open with its text; the page closes it for every other outcome.
 */
export function ReplaceCardDialog({ onCancel, onSubmit }: ReplaceCardDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const inputId = useId();
  const hintId = useId();
  const errorId = useId();
  const [value, setValue] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (!dialog.hasAttribute("open")) dialog.showModal();
    dialog.querySelector<HTMLInputElement>("input")?.focus();
    return () => {
      if (dialog.hasAttribute("open")) dialog.close();
    };
  }, []);

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (busy) return;
    const number = value.trim();
    const sent = number === "" ? null : number.replace(/[\s-]/g, "");
    setBusy(true);
    setError(null);
    const result = await onSubmit(sent);
    setBusy(false);
    if (result.kind === "cardNumberTaken") {
      setError(t("customers.error.cardNumber.taken"));
    } else if (result.kind === "invalid") {
      // The server refused the number: the same rule the form names, when the client sees which one.
      const problem = sent === null ? null : cardNumberProblem(sent);
      setError(problem ? t(PROBLEM_KEYS[problem]!) : t("common.saveFailed"));
    } else if (result.kind === "failed") {
      setError(t("common.saveFailed"));
    }
  };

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
      <form onSubmit={(event) => void submit(event)} noValidate>
        <h2 id={titleId} className={styles.title}>
          {t("customers.replaceCard.title")}
        </h2>
        <div className={styles.field}>
          <label htmlFor={inputId}>{t("customers.form.cardNumber")}</label>
          <input
            id={inputId}
            type="text"
            inputMode="numeric"
            autoComplete="off"
            value={value}
            aria-invalid={error !== null}
            aria-describedby={error ? `${hintId} ${errorId}` : hintId}
            onChange={(event) => {
              setValue(event.target.value);
              setError(null);
            }}
          />
        </div>
        <p id={hintId} className={styles.hint}>
          {t("customers.replaceCard.hint")}
        </p>
        {error && (
          <p id={errorId} role="alert" className={styles.error}>
            {error}
          </p>
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={onCancel}>
            {t("customers.form.cancel")}
          </button>
          <button type="submit" tabIndex={0} className={styles.primary} disabled={busy}>
            {t("customers.action.replaceCard")}
          </button>
        </div>
      </form>
    </dialog>
  );
}
