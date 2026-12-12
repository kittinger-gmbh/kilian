import { useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { SessionExpiredError } from "../../api/client";
import formStyles from "../../components/FormDialog.module.css";
import { t } from "../../i18n/de";
import type { TillCustomer } from "./types";
import { usePosApi } from "./usePosApi";
import styles from "./CustomerSearchDialog.module.css";

/** The customer search of the till (ui-routes.md "Kassa", section 3s): one field, results of `searchCustomers`. */
export interface CustomerSearchDialogProps {
  open: boolean;
  /** A click on a result, or Enter in the field (the first result). */
  onPick: (customer: TillCustomer) => void;
  /** "Abbrechen" and Escape. */
  onClose: () => void;
}

const DEBOUNCE_MS = 300;
const FOCUSABLE = "button:not([disabled]), input:not([disabled])";

type Results =
  | { status: "idle" }
  | { status: "failed" }
  | { status: "ready"; term: string; customers: TillCustomer[] };

const percentText = (percent: number) => String(percent).replace(".", ",");

/** "{Rabattstufe} · {p} %", or "Keine Rabattstufe". */
function levelText(level: { name: string; percent: number } | null): string {
  return level
    ? t("pos.customer.level", { name: level.name, percent: percentText(level.percent) })
    : t("pos.customer.levelNone");
}

export function CustomerSearchDialog({ open, onPick, onClose }: CustomerSearchDialogProps) {
  const api = usePosApi();
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const titleId = useId();
  const fieldId = useId();
  const [term, setTerm] = useState("");
  const [results, setResults] = useState<Results>({ status: "idle" });
  const [wasOpen, setWasOpen] = useState(open);

  // Every opening starts with an empty field.
  if (open !== wasOpen) {
    setWasOpen(open);
    if (open) {
      setTerm("");
      setResults({ status: "idle" });
    }
  }

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) {
      return;
    }
    if (open && !dialog.hasAttribute("open")) {
      openerRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
      inputRef.current?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  // The search runs after a pause in typing; an answer that is replaced by a newer term is dropped.
  const trimmed = term.trim();
  useEffect(() => {
    if (!open || trimmed === "") {
      return;
    }
    let current = true;
    const timer = window.setTimeout(() => {
      api.searchCustomers(trimmed).then(
        (customers) => {
          if (current) setResults({ status: "ready", term: trimmed, customers });
        },
        (error: unknown) => {
          if (current && !(error instanceof SessionExpiredError)) setResults({ status: "failed" });
        },
      );
    }, DEBOUNCE_MS);
    return () => {
      current = false;
      window.clearTimeout(timer);
    };
  }, [api, open, trimmed]);

  // The rows of the last answer stay until the answer for the new term replaces them; Enter picks only a current one.
  const shown = trimmed !== "" && results.status === "ready" ? results : null;
  const customers = shown?.customers ?? null;
  const current = shown?.term === trimmed ? shown.customers : null;

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      onClose();
      return;
    }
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
      className={`${formStyles.dialog} ${styles.dialog}`}
      data-density="touch"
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
      {open && (
        <>
          <h2 id={titleId} className={formStyles.title}>
            {t("pos.customer.search")}
          </h2>
          <div className={formStyles.field}>
            <label htmlFor={fieldId}>{t("pos.customer.field")}</label>
            <input
              id={fieldId}
              ref={inputRef}
              type="text"
              autoComplete="off"
              spellCheck={false}
              value={term}
              onChange={(event) => setTerm(event.target.value)}
              onKeyDown={(event) => {
                if (event.key === "Enter") {
                  event.preventDefault();
                  const first = current?.[0];
                  if (first) {
                    onPick(first);
                  }
                }
              }}
            />
          </div>
          {results.status === "failed" && trimmed !== "" && (
            <p role="alert" className={formStyles.error}>
              {t("pos.customer.searchFailed")}
            </p>
          )}
          <div className={styles.results} aria-live="polite">
            {customers !== null && customers.length === 0 && (
              <p className={styles.note}>{t("pos.customer.noResults")}</p>
            )}
            {customers !== null && customers.length > 0 && (
              <ul className={styles.list}>
                {customers.map((customer) => (
                  <li key={customer.id}>
                    <button
                      type="button"
                      tabIndex={0}
                      className={styles.row}
                      data-touch="primary"
                      onClick={() => onPick(customer)}
                    >
                      <span className={styles.name}>{customer.displayName}</span>
                      <span className={styles.meta}>
                        {[customer.plz, customer.place].filter(Boolean).join(" ")}
                      </span>
                      <span className={styles.meta}>{customer.cardNumber}</span>
                      <span className={styles.meta}>{levelText(customer.discountLevel)}</span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
          <div className={formStyles.actions}>
            <button type="button" tabIndex={0} onClick={onClose}>
              {t("common.cancel")}
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
