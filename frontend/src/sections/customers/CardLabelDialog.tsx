import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { t } from "../../i18n/de";
import { PrinterField, PrinterStatusLink, usePrinterChoice } from "../printers/PrinterField";
import {
  labelFailureText,
  labelNetworkErrorText,
  labelPrinterOutcomeText,
} from "../labels/labelTexts";
import styles from "../labels/LabelPrintDialog.module.css";
import { groupCardNumber } from "./cardNumber";
import { useCardLabelPrint } from "./useCardLabelPrint";

/** The most labels one print request may carry (contract `printCustomerCardLabels`, count 1–50). */
const MAX_LABELS = 50;
const FOCUSABLE = "button:not([disabled]), input:not([disabled])";

export interface CardLabelDialogProps {
  customerId: string;
  /** The name of the customer, for the feedback text. */
  customerName: string;
  /** The current card number (13 digits), printed grouped as on the card. */
  cardNumber: string;
  /** Cancel or Esc; the caller closes the dialog. Not called after a successful print. */
  onClose: () => void;
  /** The labels were sent; the caller closes the dialog and reports in the status bar. */
  onPrinted: (result: { labelCount: number; customerName: string; printerName: string }) => void;
}

interface FieldError {
  text: string;
  /** Shown under the count field (validation) rather than above the buttons (print outcome). */
  field: boolean;
  /** The printer of a print outcome that names it: offers the "Druckerstatus" link. */
  printerId?: string;
}

/** Whole numbers only, so a decimal or a sign is refused by the same message. */
const isWhole = (value: string) => /^\d+$/.test(value.trim());

/** The count when it is in range (1–50), else `null`. */
function parseCount(value: string): number | null {
  if (!isWhole(value)) return null;
  const count = Number(value.trim());
  return count >= 1 && count <= MAX_LABELS ? count : null;
}

/**
 * "Kundenkarte drucken" (feature 015, US6): the 006 quantity dialog for the card number of a customer. Like the 006 dialog it asks
 * for the printer and the count ("Anzahl Etiketten", default 1, at most 50); the label carries the card number only, no price.
 * The feedback texts and the printer rules are those of 006.
 */
export function CardLabelDialog({
  customerId,
  customerName,
  cardNumber,
  onClose,
  onPrinted,
}: CardLabelDialogProps) {
  const { print, busy } = useCardLabelPrint();
  const printerChoice = usePrinterChoice(null);
  const dialogRef = useRef<HTMLDialogElement>(null);
  const fieldRef = useRef<HTMLInputElement>(null);
  const titleId = useId();
  const fieldId = useId();
  const errorId = useId();
  const printerFieldId = useId();
  const [printerError, setPrinterError] = useState<string | null>(null);
  const [value, setValue] = useState("1");
  const [error, setError] = useState<FieldError | null>(null);

  // Opens the native dialog, focuses and selects the count. Closing (unmount) returns focus to the opener.
  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    if (!dialog.hasAttribute("open")) dialog.showModal();
    fieldRef.current?.focus();
    fieldRef.current?.select();
    return () => {
      if (dialog.hasAttribute("open")) dialog.close();
      opener?.focus();
    };
  }, []);

  const cancel = () => onClose();

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      cancel();
      return;
    }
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

  const confirm = async (event: FormEvent) => {
    event.preventDefault();
    if (busy) return;
    const printer = printerChoice.selected;
    if (!printer) {
      setError(null);
      setPrinterError(t("labels.printer.chooseFirst"));
      dialogRef.current?.querySelector<HTMLElement>(`[id="${printerFieldId}"]`)?.focus();
      return;
    }
    const count = parseCount(value);
    if (count === null) {
      setError({ text: t("labels.dialog.error.count"), field: true });
      fieldRef.current?.focus();
      return;
    }
    setError(null);
    const outcome = await print(customerId, count, printer.id);
    if (!outcome) return;
    const printerText = labelPrinterOutcomeText(outcome, printer.name);
    if (printerText !== null) {
      // The printer was deleted or cannot take a job: reload the field so the list shows what is there now.
      if (outcome.status !== "unknown") void printerChoice.printers.refresh();
      setError({ text: printerText, field: false, printerId: printer.id });
      return;
    }
    switch (outcome.status) {
      case "sent":
        onPrinted({ labelCount: count, customerName, printerName: printer.name });
        return;
      case "failed":
        setError({ text: labelFailureText(outcome.reason), field: false });
        return;
      case "customerRefused":
        setError({ text: t("customers.card.refused"), field: false });
        return;
      default:
        setError({ text: labelNetworkErrorText(), field: false });
    }
  };

  const describedBy = error?.field ? errorId : undefined;

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        cancel();
      }}
    >
      <h2 id={titleId} className={styles.title}>
        {t("customers.card.dialog.title")}
      </h2>
      <form noValidate onSubmit={(event) => void confirm(event)}>
        <PrinterField
          id={printerFieldId}
          choice={{
            ...printerChoice,
            select: (id) => {
              setPrinterError(null);
              printerChoice.select(id);
            },
          }}
          error={printerError}
        />
        <div className={styles.body}>
          <p className={styles.name}>
            <strong>{customerName}</strong>
          </p>
          <p className={styles.ean}>
            {t("customers.card.dialog.number", { number: groupCardNumber(cardNumber) })}
          </p>
        </div>
        <div className={styles.field}>
          <label htmlFor={fieldId}>{t("labels.dialog.count")}</label>
          <input
            id={fieldId}
            ref={fieldRef}
            type="text"
            inputMode="numeric"
            autoComplete="off"
            value={value}
            aria-invalid={error?.field ? "true" : undefined}
            aria-describedby={describedBy}
            onChange={(event) => {
              setValue(event.target.value);
              setError(null);
            }}
          />
          {error?.field && (
            <p id={errorId} role="alert" className={styles.error}>
              {error.text}
            </p>
          )}
        </div>
        {error && !error.field && (
          <p role="alert" className={styles.error}>
            <span>{error.text}</span>
            {error.printerId && (
              <>
                {" "}
                <PrinterStatusLink printerId={error.printerId} />
              </>
            )}
          </p>
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={cancel}>
            {t("labels.cancel")}
          </button>
          <button type="submit" tabIndex={0} className={styles.primary} disabled={busy}>
            {busy ? t("labels.printing") : t("labels.print")}
          </button>
        </div>
      </form>
    </dialog>
  );
}
