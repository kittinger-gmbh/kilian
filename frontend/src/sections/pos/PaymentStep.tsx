import { useState } from "react";
import { ConflictError } from "../../api/client";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { NumberPad } from "../../components/NumberPad";
import { SegmentedControl } from "../../components/SegmentedControl";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { basketTotals, type BasketAction, type BasketState } from "./basketReducer";
import { newId } from "./newId";
import { quickSelectsCents } from "./posMath";
import type { SaleInput } from "./types";
import { usePosApi } from "./usePosApi";
import styles from "./PaymentStep.module.css";

export interface PaymentStepProps {
  registerId: string;
  state: BasketState;
  dispatch: (action: BasketAction) => void;
  /** "Zurück": the basket stays as it is. */
  onBack: () => void;
  /**
   * The success text for the status bar, for example "Verkauf 2 über 9,90 € abgeschlossen."; `changeCents` is the
   * change to hand back, given only when there is some (it stays visible until the next scan).
   */
  onSold: (message: string, changeCents?: number) => void;
}

const euros = (cents: number) => formatEuro(cents / 100);

/** yyyy-MM-dd as dd.MM.yyyy. */
function germanDate(iso: string): string {
  const [year, month, day] = iso.split("-");
  return year && month && day ? `${day}.${month}.${year}` : iso;
}

/** The German text of a refusal (409) of the sale. */
function refusalText(error: ConflictError): string {
  switch (error.code) {
    case "insufficientCash":
      return t("pos.refusal.insufficientCash", {
        amount: formatEuro(error.available ?? 0),
      });
    case "dayClosed":
      return t("pos.refusal.dayClosed");
    case "dayNotClosed":
      return t("pos.refusal.dayNotClosed", { date: error.date ? germanDate(error.date) : "" });
    case "registerInactive":
      return t("pos.refusal.registerInactive");
    case "articleInactive":
      return t("pos.refusal.articleInactive", { name: error.article?.name ?? "" });
    case "articleDeleted":
      return t("pos.refusal.articleDeleted");
    case "idConflict":
      return t("pos.refusal.idConflict");
    case "noOpenDay":
      return t("pos.refusal.noOpenDay");
    default:
      return t("pos.refusal.other");
  }
}

/** Parses typed euros ("10", "10,5") into cents; null when it is no amount. */
function parseGivenCents(text: string): number | null {
  const match = /^(\d+)(?:[.,](\d{1,2}))?$/.exec(text.trim());
  return match ? Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0")) : null;
}

/** The request body of the basket; the server recomputes everything from counts and prices. */
function toSale(id: string, state: BasketState, givenCents: number | null): SaleInput {
  return {
    id,
    lines: state.lines.map((line) => ({
      articleId: line.articleId,
      count: line.countTenths / 10,
      unitPrice: line.unitPriceCents / 100,
      lineDiscount: line.lineDiscountCents / 100,
      ean: line.ean,
    })),
    discount: state.discount
      ? state.discount.kind === "amount"
        ? { kind: "amount", value: state.discount.cents / 100 }
        : { kind: "percent", value: state.discount.percent }
      : null,
    paymentMethod: "cash",
    given: givenCents === null ? null : givenCents / 100,
  };
}

/** The payment step of the sales page (ui-routes.md "Payment step"): cash only. */
export function PaymentStep({ registerId, state, dispatch, onBack, onSold }: PaymentStepProps) {
  const api = usePosApi();
  // Generated when the step opens and kept for every retry, so a repeated request is answered with the same sale.
  const [saleId] = useState(newId);
  const [givenCents, setGivenCents] = useState<number | null>(null);
  const [padOpen, setPadOpen] = useState(false);
  const [padValue, setPadValue] = useState("");
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);

  const total = basketTotals(state).totalCents;
  const pays = total > 0;
  const belowTotal = pays && givenCents !== null && givenCents < total;
  const change = pays && givenCents !== null && givenCents >= total ? givenCents - total : null;
  // The amount handed over is optional (FR-024): only an entered amount below the total blocks the sale.
  const canFinalize = !busy && !belowTotal;

  const closePad = () => {
    const parsed = parseGivenCents(padValue);
    if (parsed !== null) {
      setGivenCents(parsed);
    }
    setPadOpen(false);
  };

  const finalize = async () => {
    setBusy(true);
    setFailed(false);
    try {
      const sent = await api.recordSale(
        registerId,
        toSale(saleId, state, pays ? givenCents : null),
      );
      const message = t("pos.pay.success", {
        number: sent.number,
        amount: euros(Math.round(Number(sent.amount) * 100)),
      });
      dispatch({ type: "finalized" });
      if (change !== null && change > 0) {
        onSold(message, change);
      } else {
        onSold(message);
      }
    } catch (error) {
      if (error instanceof ConflictError) {
        setRefusal(refusalText(error));
      } else {
        setFailed(true);
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className={styles.step} aria-labelledby="pos-pay-title">
      <h2 id="pos-pay-title" className={styles.heading}>
        {t("pos.pay.title")}
      </h2>
      <p className={styles.due}>
        {total < 0
          ? t("pos.pay.payout", { amount: euros(-total) })
          : t("pos.pay.due", { amount: euros(total) })}
      </p>
      <SegmentedControl
        label={t("pos.pay.method")}
        options={[{ value: "cash", label: t("pos.pay.cash") }]}
        value="cash"
        onChange={() => {}}
      />
      {pays && (
        <>
          <div className={styles.given}>
            <button
              type="button"
              tabIndex={0}
              className={styles.givenButton}
              onClick={() => {
                setPadValue("");
                setPadOpen(true);
              }}
            >
              <span>{t("pos.pay.given")}</span>
              <span className={styles.givenValue}>
                {givenCents === null ? "" : euros(givenCents)}
              </span>
            </button>
          </div>
          <div className={styles.quick}>
            {quickSelectsCents(total).map((cents, index) => (
              <button
                key={cents}
                type="button"
                tabIndex={0}
                className={styles.quickButton}
                data-touch="primary"
                aria-pressed={givenCents === cents}
                onClick={() => setGivenCents(cents)}
              >
                {index === 0 ? t("pos.pay.exact") : t("pos.pay.quick", { amount: cents / 100 })}
              </button>
            ))}
          </div>
          <p className={styles.change} aria-live="polite">
            {change !== null ? t("pos.pay.change", { amount: euros(change) }) : ""}
          </p>
          {belowTotal && (
            <p className={styles.error} role="status">
              {t("pos.pay.belowTotal")}
            </p>
          )}
        </>
      )}
      {failed && (
        <p className={styles.error} role="alert">
          {t("pos.pay.networkFailed")}
        </p>
      )}
      <div className={styles.actions}>
        <button
          type="button"
          tabIndex={0}
          className={styles.back}
          data-touch="primary"
          onClick={onBack}
        >
          {t("pos.pay.back")}
        </button>
        <button
          type="button"
          tabIndex={0}
          className={styles.finalize}
          data-touch="primary"
          disabled={!canFinalize}
          onClick={() => void finalize()}
        >
          {t("pos.pay.finalize")}
        </button>
      </div>
      <NumberPad
        open={padOpen}
        title={t("pos.pay.given")}
        value={padValue}
        onChange={setPadValue}
        onClose={closePad}
      />
      <ConfirmDialog
        open={refusal !== null}
        title={t("pos.refusal.title")}
        body={<p>{refusal}</p>}
        confirmLabel={t("pos.refusal.close")}
        tone="neutral"
        onCancel={() => setRefusal(null)}
        onConfirm={async () => {
          setRefusal(null);
          return false;
        }}
      />
    </section>
  );
}
