import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Link, useParams } from "react-router";
import { ApiError, ConflictError, NetworkError, SessionExpiredError } from "../../api/client";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { BackLink } from "../../components/BackLink";
import { StatusBar } from "../../components/StatusBar";
import tableStyles from "../../components/ListTable.module.css";
import { formatDate, formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import { formatQuantity } from "../../lib/formatQuantity";
import { formatRate, germanDate } from "./posFormat";
import { newId } from "./newId";
import { ClearingTaxRow } from "./ClearingTaxRow";
import { useSession } from "../../session/sessionContext";
import { useCashApi } from "./useCashApi";
import { usePosApi } from "./usePosApi";
import { ReceiptBlock } from "./ReceiptBlock";
import { receiptStatusMessage } from "./ReceiptOutcome";
import { useReceiptPrint } from "./useReceiptPrint";
import type { RegisterTransactionDetails } from "./types";
import { RegisterBar } from "./RegisterBar";
import styles from "./TransactionDetailsPage.module.css";
import { ViewState } from "../../components/ViewState";
import { Badge } from "../../components/Badge";

type State =
  | { status: "loading" }
  | { status: "gone" }
  | { status: "error"; network: boolean; traceId?: string }
  | { status: "ready"; transaction: RegisterTransactionDetails };

/** The 015 fields of a recorded sale (contract `SaleCustomer`, `SaleLine`) until the generated schema carries them. */
interface SaleCustomerDetails {
  id: string;
  displayName: string;
  discountPercent: number | string;
  discountLevelName: string | null;
  customerDiscount: number | string;
}

interface LineCustomerFields {
  lineDiscountSource?: "none" | "entered" | "customer";
  lineDiscountPercent?: number | string | null;
}

/** The note under an article: "Kundenrabatt 10 %" or "Rabatt 15 %" (a percentage only; amounts show in the column). */
function lineDiscountNote(line: LineCustomerFields): string | null {
  if (line.lineDiscountPercent == null || Number(line.lineDiscountPercent) <= 0) {
    return null;
  }
  const percent = formatRate(Number(line.lineDiscountPercent));
  if (line.lineDiscountSource === "customer") {
    return t("pos.details.lineCustomerDiscount", { percent });
  }
  return line.lineDiscountSource === "entered"
    ? t("pos.details.lineEnteredDiscount", { percent })
    : null;
}

/** A signed amount with a true minus (U+2212) for a deduction; zero has no sign. */
function deduction(value: number): string {
  return value > 0 ? `−${formatEuro(value)}` : formatEuro(value);
}

/** The title per kind: "Verkauf 2", "Storno 4", "Einlage 1", "Entnahme 3". */
function titleOf(transaction: RegisterTransactionDetails): string {
  switch (transaction.kind) {
    case "sale":
      return t("pos.details.title.sale", { number: transaction.number });
    case "cancellation":
      return t("pos.details.title.cancellation", { number: transaction.number });
    case "deposit":
      return t("pos.details.title.deposit", { number: transaction.number });
    case "withdrawal":
      return t("pos.details.title.withdrawal", { number: transaction.number });
  }
}

/** "VISA" as "Visa"; the card data of a card part as "Visa •••• 4242", a missing brand or last four leaves the other one. */
function cardDataText(
  brand: string | null | undefined,
  last4: string | null | undefined,
): string | null {
  const name = brand ? brand.charAt(0).toUpperCase() + brand.slice(1).toLowerCase() : null;
  if (name && last4) return t("receipts.card", { brand: name, last4 });
  if (name) return name;
  return last4 ? `•••• ${last4}` : null;
}

/** The German text of a refusal (409) of a cancellation. */
function cancelRefusalText(error: ConflictError): string {
  switch (error.code) {
    case "alreadyCancelled":
      return t("pos.refusal.alreadyCancelled");
    case "notASale":
      return t("pos.refusal.notASale");
    case "isCancellation":
      return t("pos.refusal.isCancellation");
    case "locationInactive":
      return t("pos.refusal.locationInactive", { location: error.location ?? "" });
    case "insufficientCash":
      return t("pos.refusal.insufficientCash", { amount: formatEuro(error.available ?? 0) });
    case "dayClosed":
      return t("pos.refusal.dayClosed");
    case "dayNotClosed":
      return t("pos.refusal.dayNotClosed", { date: error.date ? germanDate(error.date) : "" });
    case "registerInactive":
      return t("pos.refusal.registerInactive");
    case "cardRefundFailed":
      return error.detailCode === "refundNotAllowed"
        ? `${t("pos.refusal.cardRefundFailed")} ${t("pos.refusal.refundNotAllowed")}`
        : t("pos.refusal.cardRefundFailed");
    case "noOpenDay":
      return t("pos.refusal.noOpenDay");
    default:
      return t("pos.refusal.other");
  }
}

/**
 * One transaction of a register (`/kassa/:id/buchungen/:transactionId`, feature 010): the sale's lines, totals and tax
 * table, the cash handed over and the change, the time and the person, and the links to the cancellation or the sale and
 * to the stock movement.
 */
export function TransactionDetailsPage() {
  const { id = "", transactionId = "" } = useParams();
  const api = usePosApi();
  const { hasPermission } = useSession();
  const headingId = useId();
  const linesId = useId();
  const taxId = useId();
  const paymentId = useId();
  const cashApi = useCashApi();
  const [attempt, setAttempt] = useState(0);
  // Cancellation: the dialog, the id of the cancellation (kept for retries) and the refusal text.
  const [cancelOpen, setCancelOpen] = useState(false);
  const [cancelId, setCancelId] = useState<string | null>(null);
  const [refusal, setRefusal] = useState<string | null>(null);
  const [answer, setAnswer] = useState<{ key: string; state: State } | null>(null);
  // "Beleg drucken" (feature 012): the outcome shows in the status bar; the details are read again when the print ended.
  const [printerName, setPrinterName] = useState<string | null>(null);
  const reload = useCallback(() => setAttempt((current) => current + 1), []);
  const receipt = useReceiptPrint(id, printerName, reload);
  const receiptNode = useMemo(
    () => receiptStatusMessage(receipt.state, (txId) => void receipt.reprint(txId)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [receipt.state, receipt.reprint],
  );
  useEffect(() => {
    let current = true;
    api.getRegister(id).then(
      (register) => {
        if (current) setPrinterName(register.receiptPrinter?.name ?? null);
      },
      () => undefined,
    );
    return () => {
      current = false;
    };
  }, [api, id]);
  // The request of this transaction and attempt; until its answer is in, the page is loading.
  const requestKey = `${transactionId}|${attempt}`;
  const state: State = answer?.key === requestKey ? answer.state : { status: "loading" };
  const title = state.status === "ready" ? titleOf(state.transaction) : null;

  useEffect(() => {
    if (title !== null) document.title = `${title} – KILIAN`;
  }, [title]);

  useEffect(() => {
    let current = true;
    const key = `${transactionId}|${attempt}`;
    api.getTransaction(id, transactionId).then(
      (transaction) => {
        if (current) setAnswer({ key, state: { status: "ready", transaction } });
      },
      (error: unknown) => {
        if (!current || error instanceof SessionExpiredError) return;
        if (error instanceof ApiError && error.status === 404) {
          setAnswer({ key, state: { status: "gone" } });
          return;
        }
        setAnswer({
          key,
          state: {
            status: "error",
            network: error instanceof NetworkError,
            traceId: error instanceof ApiError ? (error.traceId ?? undefined) : undefined,
          },
        });
      },
    );
    return () => {
      current = false;
    };
  }, [api, id, transactionId, attempt]);

  const overviewPath = `/kassa/${encodeURIComponent(id)}/tagesabschluss`;

  if (state.status === "loading") {
    return (
      <div data-density="touch">
        <ViewState kind="loading" />
      </div>
    );
  }
  if (state.status === "gone") {
    return (
      <section className={styles.page} data-density="touch">
        <BackLink fallback={overviewPath} />
        <ViewState kind="error" alert text={t("pos.details.gone")} />
      </section>
    );
  }
  if (state.status === "error") {
    return (
      <section className={styles.page} data-density="touch">
        <BackLink fallback={overviewPath} />
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={() => setAttempt((current) => current + 1)}
        />
      </section>
    );
  }

  const { transaction } = state;
  const registerPath = `/kassa/${encodeURIComponent(id)}`;
  const { lines, taxTotals, discount } = transaction;
  // Amounts on a Verrechnungskonto (feature 017): no tax rate, so they are not part of the tax totals.
  const clearingTotal = transaction.clearingTotal ?? null;
  const customer = (transaction as { customer?: SaleCustomerDetails | null }).customer ?? null;
  // The Storno confirmation: the card part goes back to the card, a cash part is paid out in cash (feature 013 US6).
  const cardPart = transaction.cardAmount != null ? Number(transaction.cardAmount) : 0;
  const cashPart = Number(transaction.amount);
  const cancelBody =
    cardPart > 0
      ? [
          t("pos.cancel.refundCard", { amount: formatEuro(cardPart) }),
          cashPart > 0 ? t("pos.cancel.payoutCash", { amount: formatEuro(cashPart) }) : null,
        ]
          .filter((sentence) => sentence !== null)
          .join(" ")
      : t("pos.cancel.body", { amount: formatEuro(transaction.amount) });

  return (
    <section className={styles.page} aria-labelledby={headingId} data-density="touch">
      <BackLink fallback={overviewPath} />
      <RegisterBar name={transaction.register.name} />
      <h1 id={headingId} className={styles.title}>
        {title}
      </h1>

      {transaction.kind === "sale" && transaction.cancelledBy === null && (
        <button
          type="button"
          tabIndex={0}
          className={styles.cancelAction}
          onClick={() => {
            setCancelId(newId());
            setCancelOpen(true);
          }}
        >
          {t("pos.cancel.action")}
        </button>
      )}

      {transaction.cancelledBy && (
        <p className={styles.status}>
          <Badge tone="danger">{t("pos.tx.cancelled")}</Badge>
          <Link
            className={styles.link}
            to={`${registerPath}/buchungen/${encodeURIComponent(transaction.cancelledBy.id)}`}
          >
            {t("pos.details.cancelledLink", { number: transaction.cancelledBy.number })}
          </Link>
        </p>
      )}
      {transaction.cancels && (
        <p className={styles.status}>
          <Link
            className={styles.link}
            to={`${registerPath}/buchungen/${encodeURIComponent(transaction.cancels.id)}`}
          >
            {t("pos.details.cancelOfLink", { number: transaction.cancels.number })}
          </Link>
        </p>
      )}

      {customer && (
        <p className={styles.customer}>
          {hasPermission("customers.view") ? (
            <Link className={styles.link} to={`/kunden/${encodeURIComponent(customer.id)}`}>
              {t("pos.details.customer", { name: customer.displayName })}
            </Link>
          ) : (
            <span className={styles.customerName}>
              {t("pos.details.customer", { name: customer.displayName })}
            </span>
          )}
          <span className={styles.customerLevel}>
            {customer.discountLevelName === null
              ? formatRate(Number(customer.discountPercent))
              : t("pos.customer.level", {
                  name: customer.discountLevelName,
                  percent: String(Number(customer.discountPercent)).replace(".", ","),
                })}
          </span>
        </p>
      )}

      <dl className={styles.fields}>
        <div>
          <dt>{t("pos.tx.time")}</dt>
          <dd>
            {formatDate(transaction.recordedAt)} {formatTime(transaction.recordedAt)}
          </dd>
        </div>
        <div>
          <dt>{t("pos.tx.person")}</dt>
          <dd>{transaction.recordedBy}</dd>
        </div>
        <div>
          <dt>{t("pos.details.businessDay")}</dt>
          <dd>{germanDate(transaction.businessDay)}</dd>
        </div>
        <div>
          <dt>{t("pos.tx.amount")}</dt>
          <dd>{formatEuro(transaction.amount)}</dd>
        </div>
        {transaction.reason && (
          <div>
            <dt>{t("pos.cash.reason")}</dt>
            <dd>{transaction.reason}</dd>
          </div>
        )}
        {transaction.paymentMethod === "cash" && (
          <div>
            <dt>{t("pos.pay.method")}</dt>
            <dd>{t("pos.pay.cash")}</dd>
          </div>
        )}
        {transaction.stockMovementId && (
          <div>
            <dt>{t("pos.details.movement")}</dt>
            <dd>
              <Link
                className={styles.link}
                to={`/start/lagerbewegungen/${encodeURIComponent(transaction.stockMovementId)}`}
              >
                {t("pos.details.movementLink")}
              </Link>
            </dd>
          </div>
        )}
      </dl>

      {lines !== undefined && (
        <section className={styles.block} aria-labelledby={linesId}>
          <h2 id={linesId}>{t("pos.sale.basket")}</h2>
          <table className={`${tableStyles.table} ${styles.lines}`} aria-labelledby={linesId}>
            <thead>
              <tr>
                <th scope="col">{t("pos.line.col.article")}</th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.line.col.count")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.line.col.price")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.line.col.discount")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.line.col.txDiscount")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.line.col.amount")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.line.col.rate")}
                </th>
                <th scope="col">{t("pos.line.col.account")}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((line) => (
                <tr key={line.position}>
                  <td className={tableStyles.labelled} data-label={t("pos.line.col.article")}>
                    <span className={styles.wrap}>{line.articleName}</span>
                    {lineDiscountNote(line as LineCustomerFields) && (
                      <span className={styles.note}>
                        {lineDiscountNote(line as LineCustomerFields)}
                      </span>
                    )}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.line.col.count")}>
                    {formatQuantity(Number(line.count))}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.line.col.price")}>
                    {formatEuro(line.unitPrice)}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.line.col.discount")}>
                    {deduction(line.lineDiscount)}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.line.col.txDiscount")}>
                    {deduction(line.distributedDiscount)}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.line.col.amount")}>
                    {formatEuro(line.lineTotal)}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.line.col.rate")}>
                    {/* No rate (Verrechnungskonto, feature 017) is not 0 %. */}
                    {line.taxRate === null
                      ? t("pos.clearing.noRate")
                      : formatRate(Number(line.taxRate))}
                  </td>
                  <td className={tableStyles.labelled} data-label={t("pos.line.col.account")}>
                    {`${line.account.accountNumber} ${line.account.name}`}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}

      <dl className={styles.totals}>
        {typeof transaction.subtotal === "number" && (
          <div>
            <dt>{t("pos.totals.subtotal")}</dt>
            <dd>{formatEuro(transaction.subtotal)}</dd>
          </div>
        )}
        {customer && Number(customer.customerDiscount) > 0 && (
          <div>
            <dt>{t("pos.totals.customerDiscount")}</dt>
            <dd className={styles.discount}>{deduction(Number(customer.customerDiscount))}</dd>
          </div>
        )}
        {discount && (
          <div>
            <dt>
              {t("pos.totals.discount", {
                label:
                  discount.kind === "percent"
                    ? formatRate(Number(discount.value))
                    : formatEuro(Number(discount.amount)),
              })}
            </dt>
            <dd className={styles.discount}>{deduction(Number(discount.amount))}</dd>
          </div>
        )}
        {typeof transaction.total === "number" && (
          <div className={styles.sum}>
            <dt>{t("pos.totals.total")}</dt>
            <dd>{formatEuro(transaction.total)}</dd>
          </div>
        )}
        {typeof transaction.given === "number" && (
          <div>
            <dt>{t("pos.details.given")}</dt>
            <dd>{formatEuro(transaction.given)}</dd>
          </div>
        )}
        {typeof transaction.change === "number" && (
          <div>
            <dt>{t("pos.details.change")}</dt>
            <dd>{formatEuro(transaction.change)}</dd>
          </div>
        )}
      </dl>

      {(transaction.kind === "sale" || transaction.kind === "cancellation") &&
        (transaction.paymentMethod === "card" || transaction.paymentMethod === "cashAndCard") && (
          <section className={styles.block} aria-labelledby={paymentId}>
            <h2 id={paymentId}>{t("pos.details.payment")}</h2>
            <dl className={styles.fields}>
              {transaction.kind === "sale" &&
                transaction.paymentMethod === "cashAndCard" &&
                typeof transaction.total === "number" &&
                transaction.cardAmount != null && (
                  <div>
                    <dt>{t("pos.details.payment.cash")}</dt>
                    <dd>{formatEuro(transaction.total - Number(transaction.cardAmount))}</dd>
                  </div>
                )}
              {transaction.cardAmount != null && (
                <div>
                  <dt>{t("pos.details.payment.card")}</dt>
                  <dd>
                    {transaction.kind === "cancellation"
                      ? t("pos.details.refund", {
                          amount: deduction(Math.abs(Number(transaction.cardAmount))),
                        })
                      : formatEuro(Number(transaction.cardAmount))}
                  </dd>
                </div>
              )}
              {transaction.card && (
                <div>
                  <dt>{t("pos.details.payment.terminal")}</dt>
                  <dd>{transaction.card.terminalName}</dd>
                </div>
              )}
              {cardDataText(transaction.card?.cardType, transaction.card?.cardLast4) && (
                <div>
                  <dt>{t("pos.details.payment.cardData")}</dt>
                  <dd>{cardDataText(transaction.card?.cardType, transaction.card?.cardLast4)}</dd>
                </div>
              )}
              {transaction.card?.transactionCode && (
                <div>
                  <dt>{t("pos.details.payment.receipt")}</dt>
                  <dd>{transaction.card.transactionCode}</dd>
                </div>
              )}
            </dl>
          </section>
        )}

      {transaction.fiscal && (
        <ReceiptBlock
          registerId={id}
          transactionId={transaction.id}
          fiscal={transaction.fiscal}
          prints={transaction.prints}
          onPrint={() => void receipt.reprint(transaction.id)}
        />
      )}

      <ConfirmDialog
        open={cancelOpen}
        title={t("pos.cancel.title", { number: transaction.number })}
        body={<p>{cancelBody}</p>}
        confirmLabel={t("pos.cancel.confirm")}
        tone="danger"
        onCancel={() => setCancelOpen(false)}
        onConfirm={async () => {
          if (cancelId === null) {
            return false;
          }
          try {
            await cashApi.cancelSale(id, transactionId, { id: cancelId });
          } catch (error) {
            if (error instanceof ConflictError) {
              setCancelOpen(false);
              setRefusal(cancelRefusalText(error));
              return false;
            }
            if (error instanceof SessionExpiredError) {
              return false;
            }
            // Network or server failure: the dialog stays open and the same id is sent again.
            return true;
          }
          setCancelOpen(false);
          // Reload the transaction: it now carries the cancellation.
          setAttempt((current) => current + 1);
          return false;
        }}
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

      <StatusBar message={receiptNode} onDismiss={receipt.dismiss} />

      {taxTotals !== undefined && (taxTotals.length > 0 || clearingTotal !== null) && (
        <section className={styles.block} aria-labelledby={taxId}>
          <h2 id={taxId}>{t("pos.details.taxTable")}</h2>
          <table className={tableStyles.table} aria-labelledby={taxId}>
            <thead>
              <tr>
                <th scope="col">{t("pos.tax.rate")}</th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.tax.gross")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.tax.net")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.tax.tax")}
                </th>
              </tr>
            </thead>
            <tbody>
              {taxTotals.map((total) => (
                <tr key={total.taxRate}>
                  <td className={tableStyles.labelled} data-label={t("pos.tax.rate")}>
                    {formatRate(Number(total.taxRate))}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.tax.gross")}>
                    {formatEuro(total.gross)}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.tax.net")}>
                    {formatEuro(total.net)}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.tax.tax")}>
                    {formatEuro(total.tax)}
                  </td>
                </tr>
              ))}
              {clearingTotal !== null && <ClearingTaxRow gross={clearingTotal} />}
            </tbody>
          </table>
        </section>
      )}
    </section>
  );
}
