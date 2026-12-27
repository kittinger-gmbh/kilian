import type { ReactNode, Ref } from "react";
import { AlertTriangleIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import styles from "./ArticleFormPage.module.css";

interface SellingPriceFieldProps {
  idOf: (suffix: string) => string;
  inputRef: Ref<HTMLInputElement>;
  hasVendor: boolean;
  /** A commission article may stay without a price (feature 017). */
  optional: boolean;
  /** The shown text: the typed one, or the suggestion until the field was touched. */
  sellingText: string;
  /** The suggested price in cents, the "exceeds maximum" marker, or null without a suggestion. */
  suggestion: number | { exceedsMaximum: true } | null;
  suggestedText: string | null;
  factorHundredths: number;
  belowBuying: boolean;
  invalid: boolean;
  /** Builds `aria-describedby` from the extra ids (adds the error id when there is an error). */
  describedBy: (field: "sellingPrice", ...extra: (string | false)[]) => string | undefined;
  /** The validation error paragraph, if any. */
  errorText: ReactNode;
  /** Typing and the suggestion button both mark the field as touched. */
  onChange: (text: string) => void;
}

/** The selling price with the suggestion from the buying price and the vendor's factor. */
export function SellingPriceField({
  idOf,
  inputRef,
  hasVendor,
  optional,
  sellingText,
  suggestion,
  suggestedText,
  factorHundredths,
  belowBuying,
  invalid,
  describedBy,
  errorText,
  onChange,
}: SellingPriceFieldProps) {
  return (
    <div className={styles.field}>
      <label htmlFor={idOf("sellingPrice")}>
        {t(optional ? "articles.form.sellingPrice.optional" : "articles.form.sellingPrice")}
      </label>
      <input
        ref={inputRef}
        id={idOf("sellingPrice")}
        type="text"
        inputMode="decimal"
        autoComplete="off"
        disabled={!hasVendor}
        value={sellingText}
        aria-invalid={invalid ? true : undefined}
        aria-describedby={describedBy(
          "sellingPrice",
          !hasVendor && idOf("sellingPrice-hint"),
          optional && idOf("sellingPrice-optional"),
          hasVendor && !!suggestion && idOf("sellingPrice-suggestion"),
          belowBuying && idOf("sellingPrice-below"),
        )}
        onChange={(event) => onChange(event.target.value)}
      />
      {!hasVendor && (
        <p id={idOf("sellingPrice-hint")} className={styles.hint}>
          {t("articles.form.buyingPrice.needsVendor")}
        </p>
      )}
      {optional && (
        <p id={idOf("sellingPrice-optional")} className={styles.hint}>
          {t("articles.form.sellingPrice.optionalHint")}
        </p>
      )}
      {typeof suggestion === "number" && (
        <div id={idOf("sellingPrice-suggestion")} className={styles.suggestion}>
          <p className={styles.hint}>
            {t("articles.form.sellingPrice.suggestion", {
              price: formatEuro(suggestion / 100),
              factor: (factorHundredths / 100).toFixed(2).replace(".", ","),
            })}
          </p>
          {sellingText !== suggestedText && (
            <button
              type="button"
              tabIndex={0}
              className={styles.textButton}
              onClick={() => onChange(suggestedText ?? "")}
            >
              {t("articles.form.sellingPrice.useSuggestion")}
            </button>
          )}
        </div>
      )}
      {typeof suggestion === "object" && suggestion !== null && (
        <p id={idOf("sellingPrice-suggestion")} className={styles.hint}>
          {t("articles.form.sellingPrice.exceedsMaximum")}
        </p>
      )}
      {belowBuying && (
        <p id={idOf("sellingPrice-below")} className={styles.warning}>
          <AlertTriangleIcon size={16} />
          {t("articles.form.sellingPrice.belowBuying")}
        </p>
      )}
      {errorText}
    </div>
  );
}
