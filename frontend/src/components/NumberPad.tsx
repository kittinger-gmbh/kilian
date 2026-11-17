import { useEffect, useId, useRef, type KeyboardEvent } from "react";
import { t } from "../i18n/de";
import styles from "./NumberPad.module.css";

/**
 * Touch number pad in a modal dialog (research R11): keys 0 to 9, the decimal comma, "Minus" where negative values make
 * sense, backspace and OK. A hardware keyboard types into the same value (a point becomes the comma). The value is a string
 * the caller parses; the pad only keeps it well-formed.
 */
export interface NumberPadProps {
  open: boolean;
  /** The dialog title and its accessible name, for example "Anzahl". */
  title: string;
  value: string;
  onChange: (value: string) => void;
  /** OK, Escape, or the dialog being dismissed. */
  onClose: () => void;
  /** Offers the "Minus" key, which toggles the sign. */
  allowNegative?: boolean;
  /** Decimals allowed after the comma; 2 when omitted. */
  maxDecimals?: number;
  /** No decimal comma at all. */
  integerOnly?: boolean;
  /** A validation message under the value (the pad stays open until the value is valid or the pad is dismissed). */
  error?: string | null;
}

const FOCUSABLE = "button:not([disabled])";
const DIGITS = ["7", "8", "9", "4", "5", "6", "1", "2", "3"];

/** Applies one key to the current text; returns the text unchanged when the key is not allowed. */
function applyKey(
  value: string,
  key: string,
  {
    allowNegative,
    maxDecimals,
    integerOnly,
  }: { allowNegative: boolean; maxDecimals: number; integerOnly: boolean },
): string {
  if (/^\d$/.test(key)) {
    const comma = value.indexOf(",");
    if (comma >= 0 && value.length - comma - 1 >= maxDecimals) {
      return value;
    }
    if (comma < 0 && (value === "0" || value === "-0")) {
      return value.slice(0, -1) + key;
    }
    return value + key;
  }
  if (key === ",") {
    if (integerOnly || maxDecimals <= 0 || value.includes(",")) {
      return value;
    }
    return value === "" || value === "-" ? `${value}0,` : `${value},`;
  }
  if (key === "-") {
    if (!allowNegative) {
      return value;
    }
    return value.startsWith("-") ? value.slice(1) : `-${value}`;
  }
  if (key === "Backspace") {
    const next = value.slice(0, -1);
    return next === "-" ? "" : next;
  }
  return value;
}

export function NumberPad({
  open,
  title,
  value,
  onChange,
  onClose,
  allowNegative = false,
  maxDecimals = 2,
  integerOnly = false,
  error = null,
}: NumberPadProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const okRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  const errorId = useId();
  const options = { allowNegative, maxDecimals: integerOnly ? 0 : maxDecimals, integerOnly };

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      okRef.current?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const press = (key: string) => onChange(applyKey(value, key, options));

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      onClose();
      return;
    }
    if (event.key === "Tab") {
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
      return;
    }
    if (event.ctrlKey || event.metaKey || event.altKey) {
      return;
    }
    const key = event.key === "." ? "," : event.key;
    if (/^\d$/.test(key) || key === "," || key === "-" || key === "Backspace") {
      event.preventDefault();
      press(key);
    }
  };

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      data-density="touch"
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        // React lets `cancel` and `close` bubble through the component tree: a pad inside another dialog must not close it.
        event.stopPropagation();
        onClose();
      }}
      onClose={(event) => {
        event.stopPropagation();
        // The native `close` event arrives asynchronously: a pad that was closed and opened again at once (the next
        // field of a list) is open again by then, and the late event of the first closing must not close it.
        if (open && !event.currentTarget.open) {
          onClose();
        }
      }}
    >
      {open && (
        <>
          <h2 id={titleId} className={styles.title}>
            {title}
          </h2>
          <output
            className={styles.value}
            data-testid="number-pad-value"
            aria-label={title}
            aria-describedby={error ? errorId : undefined}
          >
            {value}
          </output>
          {error && (
            <p id={errorId} role="alert" className={styles.error}>
              {error}
            </p>
          )}
          <div role="group" aria-label={title} className={styles.keys}>
            {DIGITS.map((digit) => (
              <button
                key={digit}
                type="button"
                tabIndex={0}
                className={styles.key}
                data-touch="primary"
                onClick={() => press(digit)}
              >
                {digit}
              </button>
            ))}
            {integerOnly || maxDecimals <= 0 ? (
              <span aria-hidden="true" />
            ) : (
              <button
                type="button"
                tabIndex={0}
                className={styles.key}
                data-touch="primary"
                onClick={() => press(",")}
              >
                ,
              </button>
            )}
            <button
              type="button"
              tabIndex={0}
              className={styles.key}
              data-touch="primary"
              onClick={() => press("0")}
            >
              0
            </button>
            <button
              type="button"
              tabIndex={0}
              className={styles.key}
              aria-label={t("numberPad.delete")}
              data-touch="primary"
              onClick={() => press("Backspace")}
            >
              <span aria-hidden="true">⌫</span>
            </button>
            {allowNegative && (
              <button
                type="button"
                tabIndex={0}
                className={`${styles.key} ${styles.wide}`}
                aria-label={t("numberPad.minus")}
                data-touch="primary"
                onClick={() => press("-")}
              >
                <span aria-hidden="true">−</span>
              </button>
            )}
            <button
              ref={okRef}
              type="button"
              tabIndex={0}
              className={`${styles.ok} ${styles.wide}`}
              data-touch="primary"
              onClick={onClose}
            >
              {t("numberPad.ok")}
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
