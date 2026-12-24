import type { Dispatch } from "react";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import type { BasketAction, BasketTotals, TransactionDiscount } from "./basketReducer";
import styles from "./SalePage.module.css";

const euros = (cents: number) => formatEuro(cents / 100);

interface SalePanelProps {
  wide: boolean;
  totals: BasketTotals;
  customerDiscount: number;
  discount: TransactionDiscount | null | undefined;
  changeCents: number | null;
  lineCount: number;
  canSell: boolean;
  registerActive: boolean;
  /** Lines in the basket or a card payment running: cash movements are locked. */
  guarded: boolean;
  dispatch: Dispatch<BasketAction>;
  onPay: () => void;
  onDiscard: () => void;
  onDiscount: () => void;
  onCash: (kind: "deposit" | "withdrawal") => void;
  /** "Nullbeleg" (feature 012). */
  onNullReceipt: () => void;
  /** The hint under the cash buttons while `guarded`; linked to them by `aria-describedby`. */
  blockedHintId: string;
}

/** The totals and the action buttons next to (or below) the basket. */
export function SalePanel({
  wide,
  totals,
  customerDiscount,
  discount,
  changeCents,
  lineCount,
  canSell,
  registerActive,
  guarded,
  dispatch,
  onPay,
  onDiscard,
  onDiscount,
  onCash,
  onNullReceipt,
  blockedHintId,
}: SalePanelProps) {
  const discountLabel =
    discount?.kind === "percent"
      ? `${String(discount.percent).replace(".", ",")} %`
      : discount
        ? euros(discount.cents)
        : "";

  return (
    <section
      className={styles.panel}
      data-sticky-bar={wide ? undefined : ""}
      aria-label={t("pos.sale.sticky")}
    >
      <dl className={styles.totals}>
        <div className={styles.totalRow}>
          <dt>{t("pos.totals.subtotal")}</dt>
          <dd>{euros(totals.subtotalCents)}</dd>
        </div>
        {customerDiscount > 0 && (
          <div className={`${styles.totalRow} ${styles.customerRow}`}>
            <dt>{t("pos.totals.customerDiscount")}</dt>
            <dd>{t("pos.line.discountAmount", { amount: euros(customerDiscount) })}</dd>
          </div>
        )}
        {discount && (
          <div className={styles.totalRow}>
            <dt>{t("pos.totals.discount", { label: discountLabel })}</dt>
            <dd>
              {t("pos.line.discountAmount", {
                amount: euros(totals.transactionDiscountCents),
              })}{" "}
              <button
                type="button"
                tabIndex={0}
                className={styles.inlineAction}
                onClick={() => dispatch({ type: "setDiscount", discount: null })}
              >
                {t("pos.line.remove")}
              </button>
            </dd>
          </div>
        )}
        <div className={`${styles.totalRow} ${styles.sum}`}>
          <dt>{t("pos.totals.total")}</dt>
          <dd>{euros(totals.totalCents)}</dd>
        </div>
      </dl>
      <p className={styles.change} aria-live="polite">
        {changeCents !== null ? t("pos.pay.change", { amount: euros(changeCents) }) : ""}
      </p>
      <div className={styles.panelActions}>
        <button
          type="button"
          tabIndex={0}
          className={styles.pay}
          data-touch="primary"
          disabled={!canSell || lineCount === 0}
          onClick={onPay}
        >
          {t("pos.action.pay")}
        </button>
        <button
          type="button"
          tabIndex={0}
          className={styles.discard}
          disabled={lineCount === 0}
          onClick={onDiscard}
        >
          {t("pos.action.discard")}
        </button>
      </div>
      <div className={styles.panelActions}>
        <button
          type="button"
          tabIndex={0}
          className={`${styles.secondary} ${styles.saleDiscount}`}
          data-touch="primary"
          disabled={!canSell || lineCount === 0}
          onClick={onDiscount}
        >
          {t("pos.action.transactionDiscount")}
        </button>
        <button
          type="button"
          tabIndex={0}
          className={styles.secondary}
          disabled={!registerActive || guarded}
          aria-describedby={guarded ? blockedHintId : undefined}
          onClick={() => onCash("deposit")}
        >
          {t("pos.action.deposit")}
        </button>
        <button
          type="button"
          tabIndex={0}
          className={styles.secondary}
          disabled={!registerActive || guarded}
          aria-describedby={guarded ? blockedHintId : undefined}
          onClick={() => onCash("withdrawal")}
        >
          {t("pos.action.withdrawal")}
        </button>
        <button
          type="button"
          tabIndex={0}
          className={styles.secondary}
          disabled={!registerActive || guarded}
          aria-describedby={guarded ? blockedHintId : undefined}
          onClick={onNullReceipt}
        >
          {t("pos.action.nullReceipt")}
        </button>
      </div>
      {guarded && (
        <p id={blockedHintId} className={styles.hint}>
          {t("pos.action.blockedHint")}
        </p>
      )}
    </section>
  );
}
