import { useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { NumberPad } from "../../components/NumberPad";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import type { TransactionDiscount } from "./basketReducer";
import { percentDiscountCents } from "./posMath";
import styles from "./DiscountDialog.module.css";

/** The transaction discount dialog (ui-routes.md "Transaction discount dialog", FR-020). */
export interface DiscountDialogProps {
  open: boolean;
  /** Subtotal after the line discounts, in cents. */
  subtotalCents: number;
  discount: TransactionDiscount | null;
  /** A return line exists: the dialog is disabled with the hint "Bei Rücknahmen ist kein Rabatt auf den Verkauf möglich.". */
  hasReturns: boolean;
  onApply: (discount: TransactionDiscount | null) => void;
  onClose: () => void;
}

type Mode = "amount" | "percent";

const FOCUSABLE = "button:not([disabled])";
const euros = (cents: number) => formatEuro(cents / 100);

/** A typed euro amount ("2,5", "2.50") in cents; null when empty or invalid. */
function parseCents(text: string): number | null {
  const match = /^(\d+)(?:[.,](\d{1,2}))?$/.exec(text.trim());
  return match ? Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0")) : null;
}

/** A typed percentage as hundredths-exact number; null when empty or invalid. */
function parsePercent(text: string): number | null {
  const match = /^(\d+)(?:[.,](\d{1,2}))?$/.exec(text.trim());
  return match ? Number(`${match[1]}.${match[2] ?? "0"}`) : null;
}

const initialText = (discount: TransactionDiscount | null) =>
  discount === null
    ? ""
    : discount.kind === "amount"
      ? (discount.cents / 100).toFixed(2).replace(".", ",")
      : String(discount.percent).replace(".", ",");

export function DiscountDialog({
  open,
  subtotalCents,
  discount,
  hasReturns,
  onApply,
  onClose,
}: DiscountDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const valueRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  const [mode, setMode] = useState<Mode>(discount?.kind ?? "amount");
  const [text, setText] = useState(initialText(discount));
  const [padOpen, setPadOpen] = useState(false);
  const [wasOpen, setWasOpen] = useState(open);

  // Every opening starts from the discount that is set now.
  if (open !== wasOpen) {
    setWasOpen(open);
    if (open) {
      setMode(discount?.kind ?? "amount");
      setText(initialText(discount));
      setPadOpen(false);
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
      valueRef.current?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
      openerRef.current?.focus();
      openerRef.current = null;
    }
  }, [open]);

  const cents = mode === "amount" ? parseCents(text) : null;
  const percent = mode === "percent" ? parsePercent(text) : null;
  const typed = text !== "";
  const valid =
    mode === "amount"
      ? cents !== null && cents > 0 && cents <= subtotalCents
      : percent !== null && percent > 0 && percent <= 100;
  const discountCents = !valid
    ? 0
    : mode === "amount"
      ? (cents ?? 0)
      : percentDiscountCents(subtotalCents, percent ?? 0);
  const label =
    mode === "percent" ? `${String(percent).replace(".", ",")} %` : euros(discountCents);
  const error =
    typed && !valid
      ? t(mode === "amount" ? "pos.discount.amountInvalid" : "pos.discount.percentInvalid")
      : null;

  const apply = () => {
    if (!valid || hasReturns) {
      return;
    }
    onApply(
      mode === "amount"
        ? { kind: "amount", cents: cents ?? 0 }
        : { kind: "percent", percent: percent ?? 0 },
    );
  };

  const modes: { value: Mode; label: string }[] = [
    { value: "amount", label: t("pos.discount.amount") },
    { value: "percent", label: t("pos.discount.percent") },
  ];
  const choose = (next: Mode) => {
    if (next !== mode) {
      setMode(next);
      setText("");
    }
  };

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

  const modeLabel = modes.find((item) => item.value === mode)?.label ?? "";
  const shownValue = typed
    ? mode === "percent"
      ? `${text} %`
      : `${text} €`
    : t("pos.discount.valueEmpty");

  return (
    <>
      <dialog
        ref={dialogRef}
        role="alertdialog"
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
        {open && (
          <>
            <h2 id={titleId} className={styles.title}>
              {t("pos.discount.title")}
            </h2>
            {hasReturns && <p className={styles.hint}>{t("pos.discount.withReturns")}</p>}
            <div role="radiogroup" aria-label={t("pos.discount.title")} className={styles.group}>
              {modes.map((item) => (
                <button
                  key={item.value}
                  type="button"
                  role="radio"
                  aria-checked={item.value === mode}
                  tabIndex={item.value === mode ? 0 : -1}
                  disabled={hasReturns}
                  className={styles.segment}
                  onClick={() => choose(item.value)}
                  onKeyDown={(event) => {
                    if (event.key.startsWith("Arrow")) {
                      event.preventDefault();
                      choose(item.value === "amount" ? "percent" : "amount");
                    }
                  }}
                >
                  {item.label}
                </button>
              ))}
            </div>
            <button
              ref={valueRef}
              type="button"
              className={styles.value}
              disabled={hasReturns}
              onClick={() => setPadOpen(true)}
            >
              {t("pos.discount.value", { mode: modeLabel, value: shownValue })}
            </button>
            {error && (
              <p role="alert" className={styles.error}>
                {error}
              </p>
            )}
            <dl className={styles.totals}>
              <div className={styles.row}>
                <dt>{t("pos.totals.subtotal")}</dt>
                <dd>{euros(subtotalCents)}</dd>
              </div>
              {valid && (
                <div className={styles.row}>
                  <dt>{t("pos.totals.discount", { label })}</dt>
                  <dd>{t("pos.line.discountAmount", { amount: euros(discountCents) })}</dd>
                </div>
              )}
              <div className={`${styles.row} ${styles.sum}`}>
                <dt>{t("pos.totals.total")}</dt>
                <dd>{euros(subtotalCents - discountCents)}</dd>
              </div>
            </dl>
            <div className={styles.actions}>
              <button type="button" onClick={onClose}>
                {t("common.cancel")}
              </button>
              {discount !== null && (
                <button type="button" className={styles.danger} onClick={() => onApply(null)}>
                  {t("pos.line.remove")}
                </button>
              )}
              <button
                type="button"
                className={styles.primary}
                disabled={!valid || hasReturns}
                onClick={apply}
              >
                {t("pos.discount.apply")}
              </button>
            </div>
          </>
        )}
      </dialog>
      <NumberPad
        open={open && padOpen}
        title={modeLabel}
        value={text}
        onChange={setText}
        onClose={() => setPadOpen(false)}
        maxDecimals={2}
      />
    </>
  );
}
