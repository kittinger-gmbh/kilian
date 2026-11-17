import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { useResourceApi } from "../../api/useResourceApi";
import { t } from "../../i18n/de";
import { formatForDisplay } from "../articles/ean";
import { readArticle } from "../articles/readArticle";
import type { ArticleDetails } from "../articles/types";
import { formatLabelPrice } from "./formatLabelPrice";
import { labelFailureText, labelNetworkErrorText, labelUnknownText } from "./labelTexts";
import { useLabelPrint } from "./useLabelPrint";
import styles from "./LabelPrintDialog.module.css";
import { ViewState } from "../../components/ViewState";

/** The most labels one print request may carry (FR-015, contract "Quantity dialog"). */
const MAX_LABELS = 50;
const FOCUSABLE = "button:not([disabled]), input:not([disabled])";

export interface LabelPrintDialogProps {
  articleId: string;
  /** The count the field starts with. */
  prefill: number;
  /** Muted text under the field, for example the rounded-up delivery total. */
  hint?: string;
  /** Shown instead of the range message when the count is above 50 (a total that came from a delivery). */
  limitMessage?: string;
  /** Cancel or Esc, and the caller closes the dialog. Not called after a successful print. */
  onClose: () => void;
  /** The labels were sent; the caller closes the dialog and reports in the status bar. */
  onPrinted: (result: { labelCount: number; articleName: string }) => void;
}

interface FieldError {
  text: string;
  /** Shown under the field (validation) rather than above the buttons (print outcome). */
  field: boolean;
}

/** Whole numbers only, so a decimal or a sign is refused by the same message. */
const isWhole = (value: string) => /^\d+$/.test(value.trim());

/** The count when it is in range, else `null`. */
function parseCount(value: string): number | null {
  if (!isWhole(value)) return null;
  const count = Number(value.trim());
  return count >= 1 && count <= MAX_LABELS ? count : null;
}

/** The quantity dialog of the label print: the article, its main EAN and price, and the count to print. */
export function LabelPrintDialog({
  articleId,
  prefill,
  hint,
  limitMessage,
  onClose,
  onPrinted,
}: LabelPrintDialogProps) {
  const { api } = useResourceApi("/api/articles");
  const { print, busy } = useLabelPrint();
  const dialogRef = useRef<HTMLDialogElement>(null);
  const fieldRef = useRef<HTMLInputElement>(null);
  const titleId = useId();
  const hintId = useId();
  const fieldId = useId();
  const errorId = useId();
  const [article, setArticle] = useState<ArticleDetails | null>(null);
  const [loadFailed, setLoadFailed] = useState(false);
  const [value, setValue] = useState(String(prefill));
  const [error, setError] = useState<FieldError | null>(null);

  const mainEan = article?.eans.find((ean) => ean.isMain)?.ean ?? null;
  const canPrint = mainEan !== null && !busy;
  // A count above 50 from the caller shows the limit message at once, and keeps it until the count changes.
  const overLimit = Boolean(limitMessage) && isWhole(value) && Number(value.trim()) > MAX_LABELS;
  const shown: FieldError | null =
    error ?? (overLimit && limitMessage ? { text: limitMessage, field: true } : null);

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

  // Reads the article on opening; the name, the main EAN and the price come from it.
  useEffect(() => {
    let current = true;
    readArticle(api, articleId).then(
      ({ article: loaded }) => {
        if (current) setArticle(loaded);
      },
      () => {
        if (current) setLoadFailed(true);
      },
    );
    return () => {
      current = false;
    };
  }, [api, articleId]);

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
    if (!article || !mainEan || busy) return;
    const count = parseCount(value);
    if (count === null) {
      const text = overLimit && limitMessage ? limitMessage : t("labels.dialog.error.count");
      setError({ text, field: true });
      fieldRef.current?.focus();
      return;
    }
    setError(null);
    const outcome = await print([{ articleId, count }]);
    if (!outcome) return;
    switch (outcome.status) {
      case "sent":
        onPrinted({ labelCount: count, articleName: article.name });
        return;
      case "failed":
        setError({ text: labelFailureText(outcome.reason), field: false });
        return;
      case "unknown":
        setError({ text: labelUnknownText(), field: false });
        return;
      case "noEan":
        setError({ text: t("labels.dialog.noEan"), field: false });
        return;
      case "priceTooHigh":
        setError({ text: t("labels.priceTooHigh"), field: false });
        return;
      default:
        setError({ text: labelNetworkErrorText(), field: false });
    }
  };

  const describedBy = [hint ? hintId : null, shown?.field ? errorId : null]
    .filter(Boolean)
    .join(" ");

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
        {t("labels.dialog.title")}
      </h2>
      <form noValidate onSubmit={(event) => void confirm(event)}>
        <div className={styles.body}>
          {!article && !loadFailed && <ViewState kind="loading" />}
          {loadFailed && <ViewState kind="error" alert text={t("labels.dialog.loadFailed")} />}
          {article && (
            <>
              <p className={styles.name}>
                <strong>{article.name}</strong>
              </p>
              {mainEan ? (
                <p className={styles.ean}>
                  {t("labels.dialog.mainEan", { ean: formatForDisplay(mainEan) })}
                </p>
              ) : (
                <p className={styles.hintText}>{t("labels.dialog.noEan")}</p>
              )}
              <p className={styles.price}>
                {t("labels.dialog.price", {
                  price: formatLabelPrice(Number(article.sellingPrice)),
                })}
              </p>
            </>
          )}
          {hint && (
            <p id={hintId} className={styles.hintText}>
              {hint}
            </p>
          )}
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
            aria-invalid={shown?.field ? "true" : undefined}
            aria-describedby={describedBy || undefined}
            onChange={(event) => {
              setValue(event.target.value);
              setError(null);
            }}
          />
          {shown?.field && (
            <p id={errorId} role="alert" className={styles.error}>
              {shown.text}
            </p>
          )}
        </div>
        {shown && !shown.field && (
          <p role="alert" className={styles.error}>
            {shown.text}
          </p>
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={cancel}>
            {t("labels.cancel")}
          </button>
          <button type="submit" tabIndex={0} className={styles.primary} disabled={!canPrint}>
            {busy ? t("labels.printing") : t("labels.print")}
          </button>
        </div>
      </form>
    </dialog>
  );
}
