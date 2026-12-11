import { useEffect, useRef, useState } from "react";
import { ConflictError, SessionExpiredError } from "../../api/client";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { AlertCircleIcon, AlertTriangleIcon } from "../../components/Icons";
import { NumberPad } from "../../components/NumberPad";
import { SegmentedControl } from "../../components/SegmentedControl";
import { useSession } from "../../session/sessionContext";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { basketTotals, type BasketAction, type BasketState } from "./basketReducer";
import { CardPaymentPanel } from "./CardPaymentPanel";
import {
  cardOutcome,
  cardRefusalText,
  cardSoldMessage,
  isCardUsable,
  markCardPaymentSeen,
  terminalReason,
  type CardOutcome,
} from "./cardMessages";
import { newId } from "./newId";
import { quickSelectsCents } from "./posMath";
import type {
  CardPayment,
  CardTerminalSummary,
  SaleInputWithCustomer,
  SaleLineCustomerInput,
  SaleLineInput,
} from "./types";
import { useCardPayment } from "./useCardPayment";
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
  /** The register's terminal as the sales page keeps it up to date (checked from the first article on). Null or missing: no card payment. */
  cardTerminal?: CardTerminalSummary | null;
  /** False while the terminal's status is still the one from the page load, not yet confirmed; "Karte" waits for the answer. */
  cardTerminalChecked?: boolean;
  /**
   * A card payment found when the page opened (resume, FR-026): an active one opens the step with its panel, an ended one
   * shows its banner. `saleId` is the id of the stored sale, so a retry is answered with the same sale.
   */
  resume?: { saleId: string; payment: CardPayment; etag: string | null };
  /** True while a card payment is starting or active: the page locks its basket and navigation. */
  onCardActiveChange?: (active: boolean) => void;
}

const euros = (cents: number) => formatEuro(cents / 100);

/** Which amount the number pad enters: the cash sale's "Gegeben", the split's "Bar-Anteil" or the split's "Gegeben". */
type PadTarget = "given" | "cashPart" | "splitGiven";

/** yyyy-MM-dd as dd.MM.yyyy. */
function germanDate(iso: string): string {
  const [year, month, day] = iso.split("-");
  return year && month && day ? `${day}.${month}.${year}` : iso;
}

/** The German text of a refusal (409) of the sale. */
function refusalText(error: ConflictError, customerName: string): string {
  switch (error.code) {
    case "customerInactive":
    case "customerNotFound":
      return t("pos.refusal.customerInactive", { name: error.displayName ?? customerName });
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

/** The request line of a basket line: the amount or percent with its source, and the customer eligibility (contract). */
function toSaleLine(
  line: BasketState["lines"][number],
  customerLinked: boolean,
): SaleLineInput & SaleLineCustomerInput {
  const discount = line.discount ?? null;
  const percent = discount?.kind === "percent" ? discount : null;
  const base = {
    articleId: line.articleId,
    count: line.countTenths / 10,
    unitPrice: line.unitPriceCents / 100,
    // A percent and an amount exclude each other: the server recomputes the amount from the percent.
    ...(percent === null ? { lineDiscount: line.lineDiscountCents / 100 } : {}),
    ean: line.ean,
  } as SaleLineInput & SaleLineCustomerInput;
  if (line.customerDiscountEligible === false) {
    base.customerDiscountEligible = false;
  }
  if (percent !== null) {
    base.lineDiscountPercent = percent.percent;
    base.lineDiscountSource = percent.source;
  } else if (discount === null && customerLinked && line.discountRemoved) {
    // "entered" without an amount: the cashier removed the customer default (contract SaleLineInputCustomerFields).
    base.lineDiscountSource = "entered";
  }
  return base;
}

/** The request body of the basket; the server recomputes everything from counts and prices. */
function toSale(
  id: string,
  state: BasketState,
  givenCents: number | null,
  paymentMethod: "cash" | "card" = "cash",
): SaleInputWithCustomer {
  const customer = state.customer ?? null;
  return {
    id,
    lines: state.lines.map((line) => toSaleLine(line, customer !== null)),
    discount: state.discount
      ? state.discount.kind === "amount"
        ? { kind: "amount", value: state.discount.cents / 100 }
        : { kind: "percent", value: state.discount.percent }
      : null,
    paymentMethod,
    given: givenCents === null ? null : givenCents / 100,
    ...(customer
      ? {
          customer: {
            id: customer.id,
            discountPercent: customer.discountPercent,
            discountLevelName: customer.discountLevelName,
          },
        }
      : {}),
  };
}

/** The payment step of the sales page (ui-routes.md "Payment step"): cash or card. */
export function PaymentStep({
  registerId,
  state,
  dispatch,
  onBack,
  onSold,
  cardTerminal,
  cardTerminalChecked = true,
  resume,
  onCardActiveChange,
}: PaymentStepProps) {
  const api = usePosApi();
  // Generated when the step opens and kept for every retry (cash or card), so a repeated request is answered with the same sale.
  const [saleId] = useState(() => resume?.saleId ?? newId());
  const [chosen, setChosen] = useState<"cash" | "card" | "split">("cash");
  const [outcome, setOutcome] = useState<CardOutcome | null>(null);
  const bannerRef = useRef<HTMLParagraphElement>(null);
  const terminal = cardTerminal ?? null;
  const card = useCardPayment(registerId, resume ?? null);
  const [givenCents, setGivenCents] = useState<number | null>(null);
  // "Bar + Karte" (US4): the cash part and its "Gegeben" are kept apart from the cash sale's amount.
  const [cashPartCents, setCashPartCents] = useState<number | null>(null);
  const [splitGivenCents, setSplitGivenCents] = useState<number | null>(null);
  const [pad, setPad] = useState<PadTarget | null>(null);
  const [padValue, setPadValue] = useState("");
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const [refusal, setRefusal] = useState<{ text: string; customerInactive: boolean } | null>(null);
  // The abort is shown as requested from the tap until the answer; the payment's flag takes over then.
  const [abortPending, setAbortPending] = useState(false);
  const [resolveOpen, setResolveOpen] = useState(false);
  const { hasPermission } = useSession();

  const refusalOf = (error: ConflictError) => ({
    text: refusalText(error, state.customer?.displayName ?? ""),
    customerInactive: error.code === "customerInactive" || error.code === "customerNotFound",
  });

  const total = basketTotals(state).totalCents;
  const pays = total > 0;
  const belowTotal = pays && givenCents !== null && givenCents < total;
  const change = pays && givenCents !== null && givenCents >= total ? givenCents - total : null;
  // The amount handed over is optional (FR-024): only an entered amount below the total blocks the sale.
  const canFinalize = !busy && !belowTotal;
  // Split (ui-routes.md "Bar + Karte"): the cash part is above zero and below the total; "Gegeben" is against it.
  const cashPartValid = cashPartCents !== null && cashPartCents > 0 && cashPartCents < total;
  const openCash = cashPartValid && cashPartCents !== null ? cashPartCents : null;
  const cashPartTooHigh = pays && cashPartCents !== null && cashPartCents >= total;
  const splitGivenBelow =
    cashPartCents !== null && splitGivenCents !== null && splitGivenCents < cashPartCents;
  const splitChange =
    cashPartCents !== null &&
    cashPartValid &&
    splitGivenCents !== null &&
    splitGivenCents >= cashPartCents
      ? splitGivenCents - cashPartCents
      : null;

  const cardOffered = terminal !== null && total > 0;
  const checking = terminal !== null && !cardTerminalChecked;
  const reason = terminal && !checking ? terminalReason(terminal.status) : null;
  const cardUsable = terminal !== null && !checking && isCardUsable(terminal.status);
  const method = cardOffered ? chosen : "cash";
  const cardActive = card.starting || (card.payment?.active ?? false);

  useEffect(() => {
    onCardActiveChange?.(cardActive);
  }, [cardActive, onCardActiveChange]);

  // The final status of the followed payment: every end without a sale shows its banner on the step (set while rendering, as
  // the state follows the payment); success finalizes the sale and the ended payment is forgotten in the effect below.
  const { payment: followed, clear: clearPayment } = card;
  const [shownEnd, setShownEnd] = useState<string | null>(null);
  if (followed && !followed.active && followed.status !== "succeeded") {
    const key = `${followed.id}:${followed.status}`;
    if (shownEnd !== key) {
      setShownEnd(key);
      setOutcome(cardOutcome(followed));
    }
  }
  const handled = useRef<string | null>(null);
  useEffect(() => {
    if (!followed || followed.active) return;
    const key = `${followed.id}:${followed.status}`;
    if (handled.current === key) return;
    handled.current = key;
    markCardPaymentSeen(followed.id);
    clearPayment();
    if (followed.status === "succeeded") {
      dispatch({ type: "finalized" });
      onSold(cardSoldMessage(followed));
    }
  }, [followed, clearPayment, dispatch, onSold]);

  // After an outcome the focus moves to its banner (ui-routes.md "Accessibility").
  useEffect(() => {
    if (outcome) bannerRef.current?.focus();
  }, [outcome]);

  // A card payment with its cash part (0 for a pure card sale) and the amount handed over for that part (US4).
  const startCard = async (cashCents: number, givenAmountCents: number | null) => {
    setOutcome(null);
    setFailed(false);
    try {
      await card.start({
        sale: toSale(saleId, state, null, "card"),
        cashPart: cashCents / 100,
        given: givenAmountCents === null ? null : givenAmountCents / 100,
      });
    } catch (error) {
      if (error instanceof SessionExpiredError) return;
      if (error instanceof ConflictError) {
        // The register already has an active payment (another device): follow it.
        if (error.code === "cardPaymentRunning" && (await card.refresh())) return;
        const text = cardRefusalText(error.code);
        if (text !== null) {
          setOutcome({ tone: "error", text });
        } else {
          setRefusal(refusalOf(error));
        }
        return;
      }
      // The answer is unknown: the payment may have started, so look before reporting a failure.
      if (!(await card.refresh())) setFailed(true);
    }
  };

  // "Zahlung abbrechen": the request carries the ETag of the last answer. 409 abortNotPossible is shown, 412 (the status moved
  // on) and other failures are no errors here: the poll keeps following the payment.
  const abort = async () => {
    const etag = card.etag;
    if (etag === null) return;
    setAbortPending(true);
    try {
      await card.abort(etag);
    } catch (error) {
      if (error instanceof SessionExpiredError) return;
      if (error instanceof ConflictError) {
        const text = error.code === "abortNotPossible" ? cardRefusalText(error.code) : null;
        if (text !== null) {
          setOutcome({ tone: "error", text });
        } else {
          await card.refresh();
        }
      }
    } finally {
      setAbortPending(false);
    }
  };

  // "Als fehlgeschlagen markieren" (Admin, unclear after 5 min): a stale or refused resolve is followed by the poll.
  const resolveFailed = async (): Promise<boolean> => {
    const etag = card.etag;
    if (etag === null) return false;
    try {
      await card.resolve(etag);
    } catch (error) {
      if (error instanceof SessionExpiredError) return true;
      await card.refresh();
    }
    return false;
  };

  const openPad = (target: PadTarget) => {
    setPadValue("");
    setPad(target);
  };

  const closePad = () => {
    const parsed = parseGivenCents(padValue);
    if (parsed !== null) {
      if (pad === "cashPart") {
        setCashPartCents(parsed);
      } else if (pad === "splitGiven") {
        setSplitGivenCents(parsed);
      } else {
        setGivenCents(parsed);
      }
    }
    setPad(null);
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
        setRefusal(refusalOf(error));
      } else {
        setFailed(true);
      }
    } finally {
      setBusy(false);
    }
  };

  const banner = outcome && (
    <p
      ref={bannerRef}
      tabIndex={-1}
      className={outcome.tone === "error" ? styles.bannerError : styles.bannerInfo}
      role={outcome.tone === "error" ? "alert" : "status"}
    >
      <AlertCircleIcon size={24} /> {outcome.text}
    </p>
  );

  if (cardActive) {
    const payment = card.payment;
    const cashPartCents = payment ? Math.round(Number(payment.cashPart) * 100) : 0;
    const canResolve = payment?.resolvable === true && hasPermission("cardTerminals.manage");
    return (
      <section className={styles.step} aria-labelledby="pos-pay-title">
        <h2 id="pos-pay-title" className={styles.heading}>
          {t("pos.pay.title")}
        </h2>
        {banner}
        <CardPaymentPanel
          status={payment?.status ?? "starting"}
          progress={payment?.progress ?? null}
          amountCents={payment ? Math.round(Number(payment.amount) * 100) : total}
          terminalName={payment?.terminal.name ?? terminal?.name ?? ""}
          cashPartCents={cashPartCents}
          changeCents={payment?.change != null ? Math.round(Number(payment.change) * 100) : null}
          onAbort={payment && card.etag !== null ? () => void abort() : undefined}
          abortRequested={(payment?.abortRequested ?? false) || abortPending}
          onResolve={canResolve ? () => setResolveOpen(true) : undefined}
        />
        <ConfirmDialog
          open={resolveOpen}
          title={t("pos.card.resolve.title")}
          body={<p>{t("pos.card.resolve.confirm")}</p>}
          confirmLabel={t("pos.card.resolve")}
          cancelLabel={t("common.cancel")}
          tone="danger"
          onCancel={() => setResolveOpen(false)}
          onConfirm={async () => {
            const stay = await resolveFailed();
            if (!stay) setResolveOpen(false);
            return stay;
          }}
        />
      </section>
    );
  }

  return (
    <section className={styles.step} aria-labelledby="pos-pay-title">
      <h2 id="pos-pay-title" className={styles.heading}>
        {t("pos.pay.title")}
      </h2>
      {banner}
      <p className={styles.due}>
        {total < 0
          ? t("pos.pay.payout", { amount: euros(-total) })
          : t("pos.pay.due", { amount: euros(total) })}
      </p>
      <SegmentedControl
        label={t("pos.pay.method")}
        options={[
          { value: "cash", label: t("pos.pay.cash") },
          ...(cardOffered
            ? [
                { value: "card", label: t("pos.pay.card"), disabled: !cardUsable },
                { value: "split", label: t("pos.pay.split"), disabled: !cardUsable },
              ]
            : []),
        ]}
        value={method}
        onChange={(value) => {
          setOutcome(null);
          setChosen(value === "card" ? "card" : value === "split" ? "split" : "cash");
        }}
      />
      {cardOffered && checking && (
        <p className={styles.reason} role="status">
          {t("pos.card.reason.checking")}
        </p>
      )}
      {cardOffered && reason && (
        <p className={reason.blocking ? styles.reasonBlocking : styles.reason} role="status">
          {reason.blocking && <AlertTriangleIcon size={20} />} {reason.text}
        </p>
      )}
      {method === "card" && (
        <p className={styles.cardAmount}>{t("pos.pay.cardAmount", { amount: euros(total) })}</p>
      )}
      {method === "cash" && pays && (
        <>
          <div className={styles.given}>
            <button
              type="button"
              tabIndex={0}
              className={styles.givenButton}
              onClick={() => openPad("given")}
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
      {method === "split" && pays && (
        <>
          <div className={styles.given}>
            <button
              type="button"
              tabIndex={0}
              className={styles.givenButton}
              onClick={() => openPad("cashPart")}
            >
              <span>{t("pos.pay.cashPart")}</span>
              <span className={styles.givenValue}>
                {cashPartCents === null ? "" : euros(cashPartCents)}
              </span>
            </button>
          </div>
          {openCash !== null && (
            <>
              <div className={styles.given}>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.givenButton}
                  onClick={() => openPad("splitGiven")}
                >
                  <span>{t("pos.pay.given")}</span>
                  <span className={styles.givenValue}>
                    {splitGivenCents === null ? "" : euros(splitGivenCents)}
                  </span>
                </button>
              </div>
              <div className={styles.quick}>
                {quickSelectsCents(openCash).map((cents, index) => (
                  <button
                    key={cents}
                    type="button"
                    tabIndex={0}
                    className={styles.quickButton}
                    data-touch="primary"
                    aria-pressed={splitGivenCents === cents}
                    onClick={() => setSplitGivenCents(cents)}
                  >
                    {index === 0 ? t("pos.pay.exact") : t("pos.pay.quick", { amount: cents / 100 })}
                  </button>
                ))}
              </div>
              <p className={styles.change} aria-live="polite">
                {splitChange !== null ? t("pos.pay.change", { amount: euros(splitChange) }) : ""}
              </p>
              <p className={styles.openCard}>
                {t("pos.pay.openForCard", { amount: euros(total - openCash) })}
              </p>
            </>
          )}
          {cashPartTooHigh && (
            <p className={styles.error} role="status">
              {t("pos.pay.cashPartTooHigh")}
            </p>
          )}
          {splitGivenBelow && (
            <p className={styles.error} role="status">
              {t("pos.pay.givenBelowCashPart")}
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
        {method === "card" ? (
          <button
            type="button"
            tabIndex={0}
            className={styles.finalize}
            data-touch="primary"
            disabled={!cardUsable}
            onClick={() => void startCard(0, null)}
          >
            {t("pos.pay.cardStart")}
          </button>
        ) : method === "split" ? (
          <button
            type="button"
            tabIndex={0}
            className={styles.finalize}
            data-touch="primary"
            disabled={!cardUsable || openCash === null || splitGivenBelow}
            onClick={() => void startCard(openCash ?? 0, splitGivenCents)}
          >
            {t("pos.pay.splitStart")}
          </button>
        ) : (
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
        )}
      </div>
      <NumberPad
        open={pad !== null}
        title={pad === "cashPart" ? t("pos.pay.cashPart") : t("pos.pay.given")}
        value={padValue}
        onChange={setPadValue}
        onClose={closePad}
      />
      <ConfirmDialog
        open={refusal !== null}
        title={t("pos.refusal.title")}
        body={<p>{refusal?.text}</p>}
        confirmLabel={
          refusal?.customerInactive ? t("pos.refusal.removeCustomer") : t("pos.refusal.close")
        }
        cancelLabel={refusal?.customerInactive ? t("pos.refusal.close") : undefined}
        tone={refusal?.customerInactive ? "accent" : "neutral"}
        onCancel={() => setRefusal(null)}
        onConfirm={async () => {
          if (refusal?.customerInactive) {
            // The sale goes on without the customer: back to the basket, where the defaults are gone.
            dispatch({ type: "removeCustomer" });
            setRefusal(null);
            onBack();
            return false;
          }
          setRefusal(null);
          return false;
        }}
      />
    </section>
  );
}
