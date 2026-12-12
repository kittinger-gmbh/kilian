import { useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { NumberPad } from "../../components/NumberPad";
import { SegmentedControl } from "../../components/SegmentedControl";
import formStyles from "../../components/FormDialog.module.css";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import type { TransactionDiscount } from "./basketReducer";
import { percentDiscountCents } from "./posMath";
import styles from "./DiscountDialog.module.css";

/**
 * The line discount dialog (ui-routes.md "Kassa"): € or %, a value field, "Übernehmen", "Rabatt entfernen". It replaces the
 * euro pad of the basket line. A value of 0 removes the discount (FR-027a), an entered value replaces the customer default.
 */
export interface LineDiscountDialogProps {
  open: boolean;
  /** The line amount before the discount, in cents (positive). */
  lineAmountCents: number;
  /** The discount the line has now, entered or from the customer; null without one. */
  discount: TransactionDiscount | null;
  onApply: (discount: TransactionDiscount) => void;
  onRemove: () => void;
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

/** A typed percentage (two decimals at most); null when empty or invalid. */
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

export function LineDiscountDialog({
  open,
  lineAmountCents,
  discount,
  onApply,
  onRemove,
  onClose,
}: LineDiscountDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const openerRef = useRef<HTMLElement | null>(null);
  const valueRef = useRef<HTMLButtonElement>(null);
  const titleId = useId();
  const [mode, setMode] = useState<Mode>(discount?.kind ?? "amount");
  const [text, setText] = useState(initialText(discount));
  const [padOpen, setPadOpen] = useState(false);
  const [wasOpen, setWasOpen] = useState(open);

  // Every opening starts from the discount the line has now.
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

  const typed = text !== "";
  const cents = mode === "amount" ? parseCents(text) : null;
  const percent = mode === "percent" ? parsePercent(text) : null;
  // 0 is the explicit removal, not an error.
  const removal = (mode === "amount" ? cents === 0 : percent === 0) && typed;
  const valid =
    mode === "amount"
      ? cents !== null && cents > 0 && cents <= lineAmountCents
      : percent !== null && percent > 0 && percent <= 100;
  const error =
    typed && !valid && !removal
      ? mode === "percent"
        ? t("pos.discount.percentInvalid")
        : cents !== null && cents > lineAmountCents
          ? t("pos.line.discountExceeds")
          : t("pos.discount.amountInvalid")
      : null;
  const canApply = removal || valid;

  const apply = () => {
    if (removal) {
      onRemove();
      return;
    }
    if (!valid) {
      return;
    }
    onApply(
      mode === "amount"
        ? { kind: "amount", cents: cents ?? 0 }
        : { kind: "percent", percent: percent ?? 0 },
    );
  };

  const modes: { value: Mode; label: string }[] = [
    { value: "amount", label: "€" },
    { value: "percent", label: "%" },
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

  const sign = mode === "amount" ? "€" : "%";
  const shownValue = typed
    ? mode === "percent"
      ? `${text} %`
      : text
    : t("pos.line.discountValueEmpty");
  const discountCents = !valid
    ? 0
    : mode === "amount"
      ? (cents ?? 0)
      : percentDiscountCents(lineAmountCents, percent ?? 0);

  return (
    <>
      <dialog
        ref={dialogRef}
        className={formStyles.dialog}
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
              {t("pos.line.discountDialog")}
            </h2>
            <SegmentedControl
              label={t("pos.line.discountDialog")}
              options={modes}
              value={mode}
              onChange={choose}
            />
            <button
              ref={valueRef}
              type="button"
              tabIndex={0}
              className={styles.value}
              onClick={() => {
                setText("");
                setPadOpen(true);
              }}
            >
              {`${sign} ${shownValue}`}
            </button>
            {error && (
              <p role="alert" className={formStyles.error}>
                {error}
              </p>
            )}
            <dl className={styles.totals}>
              <div className={styles.row}>
                <dt>{t("pos.line.col.price")}</dt>
                <dd>{euros(lineAmountCents)}</dd>
              </div>
              {valid && discountCents > 0 && (
                <div className={styles.row}>
                  <dt>{t("pos.line.discount")}</dt>
                  <dd>{t("pos.line.discountAmount", { amount: euros(discountCents) })}</dd>
                </div>
              )}
              <div className={`${styles.row} ${styles.sum}`}>
                <dt>{t("pos.totals.total")}</dt>
                <dd>{euros(lineAmountCents - (valid ? discountCents : 0))}</dd>
              </div>
            </dl>
            <div className={formStyles.actions}>
              <button type="button" tabIndex={0} onClick={onClose}>
                {t("common.cancel")}
              </button>
              {discount !== null && (
                <button type="button" tabIndex={0} className={formStyles.danger} onClick={onRemove}>
                  {t("pos.line.removeDiscount")}
                </button>
              )}
              <button
                type="button"
                tabIndex={0}
                className={formStyles.primary}
                disabled={!canApply}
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
        title={mode === "amount" ? t("pos.discount.amount") : t("pos.discount.percent")}
        value={text}
        onChange={setText}
        onClose={() => setPadOpen(false)}
        maxDecimals={mode === "percent" ? 3 : 2}
      />
    </>
  );
}
