import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { parseDecimal, parseQuantity } from "../../components/decimal";
import styles from "../../components/FormDialog.module.css";
import { t, type MessageKey } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import { formatQuantity } from "../../lib/formatQuantity";
import { useDecimalConfirm } from "../../components/useDecimalConfirm";
import { playError, playSuccess } from "../../components/camera/feedbackTones";
import countStyles from "./CountDialog.module.css";
import type { InventoryArticle } from "./types";
import { Badge } from "../../components/Badge";

/** What the count dialog saves: the quantity, the valuation of the entry and "Bewertung merken". */
export interface CountInput {
  quantity: number;
  valuation: number;
  rememberValuation: boolean;
}

/** The answer of the save: saved, the article changed meanwhile (412), or failed (the dialog stays open). */
export type CountSaveResult =
  | { kind: "saved"; revaluedCount: number }
  | { kind: "articleChanged"; article: InventoryArticle }
  | { kind: "failed" };

export interface CountDialogProps {
  article: InventoryArticle;
  /** Edit of an entry; absent for a new count. */
  initial?: { quantity: number; valuation: number; isValuationAdjusted: boolean };
  /** `articles.edit`: without it "Bewertung merken" is disabled. */
  canRemember: boolean;
  onSave(input: CountInput): Promise<CountSaveResult>;
  /** The composed success text; the parent closes the dialog. */
  onSaved(message: string): void;
  /** Escape and "Abbrechen". */
  onCancel(): void;
}

const FOCUSABLE = "button:not([disabled]), input:not([disabled])";

type FieldName = "quantity" | "valuation";

/** A euro value in the form's text, e.g. 3.98 becomes "3,98". */
function euroText(value: number): string {
  return value.toFixed(2).replace(".", ",");
}

/** A count above 0 with at most three decimals, or null. */
function parseCount(text: string): number | null {
  const value = parseQuantity(text);
  return value !== null && value > 0 ? value : null;
}

/** A valuation from 0,00 to 99.999,99 with at most two decimals, or null. */
function parseValuation(text: string): number | null {
  const parsed = parseDecimal(text);
  if (!parsed || parsed.decimals > 2 || parsed.value > 99999.99) {
    return null;
  }
  return parsed.value;
}

function savedMessage(name: string, quantity: number, remembered: boolean, revalued: number) {
  const base = t("inventory.count.saved", { name, count: formatQuantity(quantity) });
  if (!remembered) {
    return base;
  }
  if (revalued === 0) {
    return `${base}${t("inventory.count.saved.remembered")}`;
  }
  const key: MessageKey =
    revalued === 1 ? "inventory.count.saved.revalued.one" : "inventory.count.saved.revalued.other";
  return `${base}${t(key, { count: revalued })}`;
}

/**
 * The count dialog of the manual mode (ui-routes "Count dialog", research R6): the quantity and the valuation of one
 * article. Mounted only while it is open: it opens on mount and returns the focus to its opener when it closes.
 */
export function CountDialog({
  article: given,
  initial,
  canRemember,
  onSave,
  onSaved,
  onCancel,
}: CountDialogProps) {
  const [article, setArticle] = useState(given);
  const baseId = useId();
  const dialogRef = useRef<HTMLDialogElement>(null);
  const quantityRef = useRef<HTMLInputElement>(null);
  const valuationRef = useRef<HTMLInputElement>(null);
  const savingRef = useRef(false);
  const mounted = useRef(true);
  const [setup] = useState(() => ({
    // Captured while rendering: the effects below move the focus, the opener must be the element before.
    opener: document.activeElement instanceof HTMLElement ? document.activeElement : null,
    editing: initial !== undefined,
  }));
  const [quantityText, setQuantityText] = useState(initial ? formatQuantity(initial.quantity) : "");
  const [valuationText, setValuationText] = useState(
    euroText(initial?.valuation ?? given.defaultValuation),
  );
  const [remember, setRemember] = useState(false);
  const [errors, setErrors] = useState<Partial<Record<FieldName, string>>>({});
  const [saving, setSaving] = useState(false);
  const [failed, setFailed] = useState(false);
  const [changed, setChanged] = useState(false);
  const decimal = useDecimalConfirm();

  useEffect(() => {
    mounted.current = true;
    const dialog = dialogRef.current;
    dialog?.showModal();
    const field = quantityRef.current;
    field?.focus();
    if (setup.editing) {
      field?.select();
    }
    return () => {
      mounted.current = false;
      dialog?.close();
      setup.opener?.focus();
    };
  }, [setup]);

  const ids = {
    quantity: `${baseId}-quantity`,
    quantityError: `${baseId}-quantity-error`,
    valuation: `${baseId}-valuation`,
    valuationHint: `${baseId}-valuation-hint`,
    valuationError: `${baseId}-valuation-error`,
    remember: `${baseId}-remember`,
    rememberHint: `${baseId}-remember-hint`,
    title: `${baseId}-title`,
  };

  const valuationHintKey: MessageKey = initial?.isValuationAdjusted
    ? "inventory.count.valuation.adjusted"
    : article.valueBasis === "valuation"
      ? "inventory.count.valuation.basisValuation"
      : "inventory.count.valuation.basisBuyingPrice";

  const save = async (quantity: number, valuation: number) => {
    if (savingRef.current) return;
    savingRef.current = true;
    setSaving(true);
    setFailed(false);
    setChanged(false);
    let result: CountSaveResult;
    try {
      result = await onSave({ quantity, valuation, rememberValuation: remember });
    } catch {
      result = { kind: "failed" };
    }
    savingRef.current = false;
    if (!mounted.current) return;
    setSaving(false);
    if (result.kind === "saved") {
      playSuccess();
      onSaved(savedMessage(article.name, quantity, remember, result.revaluedCount));
      return;
    }
    playError();
    if (result.kind === "articleChanged") {
      // The current article and its default valuation replace the stale ones; the user confirms again.
      setArticle(result.article);
      setValuationText(euroText(result.article.defaultValuation));
      setChanged(true);
      return;
    }
    setFailed(true);
  };

  const submit = (event?: FormEvent) => {
    event?.preventDefault();
    if (savingRef.current) return;
    setFailed(false);
    const quantity = parseCount(quantityText);
    const valuation = parseValuation(valuationText);
    const found: Partial<Record<FieldName, string>> = {};
    if (quantity === null) found.quantity = t("inventory.count.error.quantity");
    if (valuation === null) found.valuation = t("inventory.count.error.valuation");
    setErrors(found);
    if (quantity === null || valuation === null) {
      playError();
      const first = quantity === null ? quantityRef : valuationRef;
      queueMicrotask(() => first.current?.focus());
      return;
    }
    // A decimal count asks for confirmation first (research R9); whole numbers go through at once.
    decimal.confirm({
      key: "quantity",
      articleName: article.name,
      value: quantity,
      accept: () => void save(quantity, valuation),
      correct: () => {
        quantityRef.current?.focus();
        quantityRef.current?.select();
      },
    });
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      onCancel();
      return;
    }
    if (event.key !== "Tab") {
      return;
    }
    // Tab wraps inside the dialog, as the other dialogs do.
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

  const valuationDescribedBy = [ids.valuationHint, errors.valuation && ids.valuationError]
    .filter(Boolean)
    .join(" ");
  const quantityDescribedBy = errors.quantity ? ids.quantityError : undefined;
  const factor = article.vendor.calculationFactor.toFixed(2).replace(".", ",");

  return (
    <>
      <dialog
        ref={dialogRef}
        className={styles.dialog}
        aria-labelledby={ids.title}
        onKeyDown={onKeyDown}
        onCancel={(event) => {
          event.preventDefault();
          onCancel();
        }}
      >
        <h2 id={ids.title} className={styles.title}>
          {article.name}
          {!article.isActive && (
            <>
              {" "}
              <Badge>{t("inventory.count.deactivated")}</Badge>
            </>
          )}
        </h2>
        <dl className={styles.facts}>
          <dt>{t("inventory.count.vendor")}</dt>
          <dd>{article.vendor.name}</dd>
          <dt>{t("inventory.count.manufacturerNumber")}</dt>
          <dd>{article.manufacturerNumber ?? t("inventory.count.noManufacturerNumber")}</dd>
          <dt>{t("inventory.count.category")}</dt>
          <dd>{article.categoryDisplayName}</dd>
          <dt>{t("inventory.count.buyingPrice")}</dt>
          <dd>{formatEuro(article.buyingPrice)}</dd>
          <dt>{t("inventory.count.sellingPrice")}</dt>
          <dd>{formatEuro(article.sellingPrice)}</dd>
          <dt>{t("inventory.count.factor")}</dt>
          <dd>{factor}</dd>
        </dl>
        <form noValidate onSubmit={submit}>
          <div className={styles.field}>
            <label htmlFor={ids.quantity}>{t("inventory.count.quantity")}</label>
            <input
              ref={quantityRef}
              id={ids.quantity}
              type="text"
              inputMode="decimal"
              autoComplete="off"
              value={quantityText}
              aria-invalid={errors.quantity ? true : undefined}
              aria-describedby={quantityDescribedBy}
              onChange={(event) => {
                setQuantityText(event.target.value);
                setErrors((current) => ({ ...current, quantity: undefined }));
              }}
            />
            {errors.quantity && (
              <p id={ids.quantityError} className={styles.error}>
                {errors.quantity}
              </p>
            )}
          </div>
          <div className={styles.field}>
            <label htmlFor={ids.valuation}>{t("inventory.count.valuation")}</label>
            <input
              ref={valuationRef}
              id={ids.valuation}
              type="text"
              inputMode="decimal"
              autoComplete="off"
              value={valuationText}
              aria-invalid={errors.valuation ? true : undefined}
              aria-describedby={valuationDescribedBy}
              onChange={(event) => {
                setValuationText(event.target.value);
                setErrors((current) => ({ ...current, valuation: undefined }));
              }}
            />
            <p id={ids.valuationHint} className={styles.hint}>
              {t(valuationHintKey)}
            </p>
            {errors.valuation && (
              <p id={ids.valuationError} className={styles.error}>
                {errors.valuation}
              </p>
            )}
          </div>
          <div className={countStyles.remember}>
            <input
              id={ids.remember}
              type="checkbox"
              checked={remember}
              disabled={!canRemember}
              aria-describedby={ids.rememberHint}
              onChange={(event) => setRemember(event.target.checked)}
            />
            <label htmlFor={ids.remember}>{t("inventory.count.remember")}</label>
          </div>
          <p id={ids.rememberHint} className={styles.hint}>
            {t("inventory.count.remember.hint")}
          </p>
          {changed && (
            <p role="alert" className={styles.error}>
              {t("inventory.count.articleChanged")}
            </p>
          )}
          {failed && (
            <p role="alert" className={styles.error}>
              {t("common.saveFailed")}
            </p>
          )}
          <div className={styles.actions}>
            <button type="submit" tabIndex={0} className={styles.primary} disabled={saving}>
              {saving ? t("inventory.dialog.saving") : t("inventory.count.save")}
            </button>
            <button type="button" tabIndex={0} onClick={onCancel}>
              {t("common.cancel")}
            </button>
          </div>
        </form>
      </dialog>
      {decimal.dialog}
    </>
  );
}
