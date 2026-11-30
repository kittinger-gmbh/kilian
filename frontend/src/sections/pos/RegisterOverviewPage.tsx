import { useEffect, useId, useState } from "react";
import { Link, useParams, useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import tableStyles from "../../components/ListTable.module.css";
import { formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { Pagination } from "../articles/Pagination";
import { formatEuro } from "../articles/formatEuro";
import { formatRate, germanDate } from "./posFormat";
import { usePosApi } from "./usePosApi";
import type { RegisterOverview, RegisterTransaction, TransactionKind } from "./types";
import styles from "./RegisterOverviewPage.module.css";
import { ViewState } from "../../components/ViewState";
import { Badge } from "../../components/Badge";

/** Transactions per page (contract: paged 50, newest first). */
const PAGE_SIZE = 50;

const KIND_KEY: Record<
  TransactionKind,
  "pos.kind.sale" | "pos.kind.cancellation" | "pos.kind.deposit" | "pos.kind.withdrawal"
> = {
  sale: "pos.kind.sale",
  cancellation: "pos.kind.cancellation",
  deposit: "pos.kind.deposit",
  withdrawal: "pos.kind.withdrawal",
};

type Answer =
  | { key: string; status: "ready"; overview: RegisterOverview }
  | { key: string; status: "gone" }
  | { key: string; status: "error"; network: boolean; traceId?: string };

/**
 * The overview of a register's open (or latest) day, or of the day given as `?datum=yyyy-MM-dd` (`/kassa/:id/uebersicht`,
 * feature 010): the balance first, then the day's figures, the tax table and the transactions, paged by 50.
 * The day and the page live in the address (guideline 3d): `datum`, and `page` (left out on page 1). A page change
 * replaces the history entry, so Back leaves the overview.
 */
export function RegisterOverviewPage() {
  const { id = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const date = params.get("datum") ?? undefined;
  const page = parsePage(params.get("page"));
  const changePage = (next: number) => {
    const updated = new URLSearchParams(params);
    if (next > 1) {
      updated.set("page", String(next));
    } else {
      updated.delete("page");
    }
    setParams(updated, { replace: true });
  };
  // The state of the overview starts again when another day or register is asked for.
  return (
    <Overview
      key={`${id}|${date ?? ""}`}
      registerId={id}
      date={date}
      page={page}
      onPageChange={changePage}
    />
  );
}

/** The page of the address: a whole number from 1; anything else is the first page. */
function parsePage(value: string | null): number {
  const page = Number(value);
  return Number.isInteger(page) && page >= 1 ? page : 1;
}

function Overview({
  registerId,
  date,
  page,
  onPageChange,
}: {
  registerId: string;
  date?: string;
  page: number;
  onPageChange: (page: number) => void;
}) {
  const api = usePosApi();
  const headingId = useId();
  const taxId = useId();
  const transactionsId = useId();
  const [attempt, setAttempt] = useState(0);
  const [answer, setAnswer] = useState<Answer | null>(null);
  // The request of this page and attempt; an answer for another request is not shown as the current one.
  const requestKey = `${page}|${attempt}`;

  useEffect(() => {
    let current = true;
    const key = `${page}|${attempt}`;
    api.getOverview(registerId, { date, page }).then(
      (overview) => {
        if (current) setAnswer({ key, status: "ready", overview });
      },
      (error: unknown) => {
        if (!current || error instanceof SessionExpiredError) return;
        if (error instanceof ApiError && error.status === 404) {
          setAnswer({ key, status: "gone" });
          return;
        }
        setAnswer({
          key,
          status: "error",
          network: error instanceof NetworkError,
          traceId: error instanceof ApiError ? (error.traceId ?? undefined) : undefined,
        });
      },
    );
    return () => {
      current = false;
    };
  }, [api, registerId, date, page, attempt]);

  // The previous answer stays on screen while the next page loads (guideline 3d); only the first load is a placeholder.
  const shown = answer;
  // The tab title names the register once the overview is known (ui-routes.md: "Übersicht {Kassa} – KILIAN").
  const registerName = shown?.status === "ready" ? shown.overview.register.name : null;
  useEffect(() => {
    if (registerName !== null) {
      document.title = `${t("pos.overview.title", { register: registerName })} – KILIAN`;
    }
  }, [registerName]);

  if (shown === null) {
    return (
      <div data-density="touch">
        <ViewState kind="loading" />
      </div>
    );
  }
  if (shown.status === "gone") {
    return (
      <div data-density="touch">
        <ViewState kind="error" alert text={t("pos.overview.gone")} />
      </div>
    );
  }
  if (shown.status === "error") {
    return (
      <div data-density="touch">
        <ViewState
          kind="error"
          text={
            shown.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: shown.traceId ?? "-" })
          }
          onRetry={() => setAttempt((current) => current + 1)}
        />
      </div>
    );
  }

  const { overview } = shown;
  const figures = overview.day?.figures ?? null;
  const pageCount = Math.max(1, Math.ceil(overview.totalCount / PAGE_SIZE));
  const dayStatus = !overview.day
    ? t("pos.status.none")
    : overview.day.status === "open"
      ? t("pos.overview.dayOpen")
      : t("pos.status.closed");

  return (
    <section
      className={styles.page}
      data-density="touch"
      aria-labelledby={headingId}
      aria-busy={answer?.key !== requestKey}
    >
      <h1 id={headingId} className={styles.title}>
        {t("pos.overview.title", { register: overview.register.name })}
      </h1>
      <p className={styles.balance}>
        {t("pos.overview.balance", { amount: formatEuro(overview.balance) })}
      </p>
      <p className={styles.day}>
        {overview.day && (
          <span>{t("pos.overview.day", { date: germanDate(overview.day.date) })}</span>
        )}
        <span className={styles.dayStatus}>{dayStatus}</span>
      </p>

      {figures !== null && (
        <>
          <dl className={styles.figures}>
            <Figure
              label={t("pos.overview.openingBalance")}
              value={formatEuro(figures.openingBalance)}
            />
            <Figure label={t("pos.overview.sales")} value={String(figures.salesCount)} />
            <Figure label={t("pos.overview.turnover")} value={formatEuro(figures.grossTurnover)} />
            {figures.cardCount > 0 && (
              <>
                <Figure
                  label={t("pos.overview.cashTurnover")}
                  value={formatEuro(figures.cashTurnover)}
                />
                <Figure
                  label={t("pos.overview.cardTurnover", { count: figures.cardCount })}
                  value={formatEuro(figures.cardTurnover)}
                />
              </>
            )}
            <Figure label={t("pos.overview.returns")} value={formatEuro(figures.returnsTotal)} />
            <Figure
              label={t("pos.overview.cancellations", { count: figures.cancellationsCount })}
              value={formatEuro(figures.cancellationsTotal)}
            />
            <Figure
              label={t("pos.overview.discounts")}
              value={formatEuro(figures.discountsTotal)}
            />
            <Figure label={t("pos.overview.deposits")} value={formatEuro(figures.deposits)} />
            <Figure label={t("pos.overview.withdrawals")} value={formatEuro(figures.withdrawals)} />
            <Figure
              label={
                figures.cardCount > 0 ? t("pos.overview.expectedCash") : t("pos.overview.expected")
              }
              value={formatEuro(figures.expectedBalance)}
            />
          </dl>

          <section className={styles.block} aria-labelledby={taxId}>
            <h2 id={taxId}>{t("pos.overview.taxTable")}</h2>
            <table className={tableStyles.table} aria-labelledby={taxId}>
              <colgroup>
                <col />
                <col />
                <col />
                <col />
              </colgroup>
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
                {figures.taxTotals.map((total) => (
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
              </tbody>
            </table>
          </section>
        </>
      )}

      <section className={styles.block} aria-labelledby={transactionsId}>
        <h2 id={transactionsId}>{t("pos.overview.transactions")}</h2>
        <table className={tableStyles.table} aria-labelledby={transactionsId}>
          <colgroup>
            <col className={styles.colNumber} />
            <col className={styles.colTime} />
            <col />
            <col className={styles.colAmount} />
            <col />
            <col />
          </colgroup>
          <thead>
            <tr>
              <th scope="col">{t("pos.tx.number")}</th>
              <th scope="col">{t("pos.tx.time")}</th>
              <th scope="col">{t("pos.tx.kind")}</th>
              <th scope="col" className={tableStyles.numeric}>
                {t("pos.tx.amount")}
              </th>
              <th scope="col">{t("pos.tx.person")}</th>
              <th scope="col">{t("pos.tx.paymentMethod")}</th>
            </tr>
          </thead>
          <tbody>
            {overview.transactions.map((transaction) => (
              <TransactionRow
                key={transaction.id}
                registerId={registerId}
                transaction={transaction}
              />
            ))}
          </tbody>
        </table>
        <Pagination page={overview.page} pageCount={pageCount} onPageChange={onPageChange} />
      </section>
    </section>
  );
}

/** The payment method of a transaction ("Zahlart"); a transaction without one (deposits, withdrawals) shows a dash. */
function paymentMethodText(method: RegisterTransaction["paymentMethod"]): string {
  switch (method) {
    case "cash":
      return t("pos.tx.paymentMethod.cash");
    case "card":
      return t("pos.tx.paymentMethod.card");
    case "cashAndCard":
      return t("pos.tx.paymentMethod.cashAndCard");
    default:
      return "–";
  }
}

function Figure({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{value}</dd>
    </div>
  );
}

function TransactionRow({
  registerId,
  transaction,
}: {
  registerId: string;
  transaction: RegisterTransaction;
}) {
  return (
    <tr>
      <td data-label={t("pos.tx.number")}>
        <Link
          className={styles.numberLink}
          to={`/kassa/${encodeURIComponent(registerId)}/buchungen/${encodeURIComponent(transaction.id)}`}
        >
          {transaction.number}
        </Link>
      </td>
      <td className={tableStyles.labelled} data-label={t("pos.tx.time")}>
        {formatTime(transaction.recordedAt)}
      </td>
      <td className={tableStyles.labelled} data-label={t("pos.tx.kind")}>
        <span>{t(KIND_KEY[transaction.kind])}</span>
        {transaction.cancelledBy !== null && (
          <>
            {" "}
            <Badge tone="danger">{t("pos.tx.cancelled")}</Badge>
          </>
        )}
      </td>
      <td
        className={`${tableStyles.labelled} ${tableStyles.numeric}`}
        data-label={t("pos.tx.amount")}
      >
        {formatEuro(transaction.amount)}
      </td>
      <td className={tableStyles.labelled} data-label={t("pos.tx.person")}>
        {transaction.recordedBy}
      </td>
      <td className={tableStyles.labelled} data-label={t("pos.tx.paymentMethod")}>
        {paymentMethodText(transaction.paymentMethod)}
      </td>
    </tr>
  );
}
