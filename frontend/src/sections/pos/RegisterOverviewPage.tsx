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
 */
export function RegisterOverviewPage() {
  const { id = "" } = useParams();
  const [params] = useSearchParams();
  const date = params.get("datum") ?? undefined;
  // The page starts again at the first page when another day is asked for.
  return <Overview key={`${id}|${date ?? ""}`} registerId={id} date={date} />;
}

function Overview({ registerId, date }: { registerId: string; date?: string }) {
  const api = usePosApi();
  const headingId = useId();
  const taxId = useId();
  const transactionsId = useId();
  const [page, setPage] = useState(1);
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

  if (shown === null) {
    return <p>{t("loading")}</p>;
  }
  if (shown.status === "gone") {
    return (
      <p role="alert" className={styles.message}>
        {t("pos.overview.gone")}
      </p>
    );
  }
  if (shown.status === "error") {
    return (
      <div className={styles.message}>
        <p>
          {shown.network
            ? t("error.network.body")
            : t("error.unexpected.body", { traceId: shown.traceId ?? "-" })}
        </p>
        <button type="button" onClick={() => setAttempt((current) => current + 1)}>
          {t("error.retry")}
        </button>
      </div>
    );
  }

  const { overview } = shown;
  const figures = overview.day?.figures ?? null;
  const pageCount = Math.max(1, Math.ceil(overview.totalCount / PAGE_SIZE));
  const dayStatus =
    overview.day === null
      ? t("pos.status.none")
      : overview.day.status === "open"
        ? t("pos.overview.dayOpen")
        : t("pos.status.closed");

  return (
    <section
      className={styles.page}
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
        {overview.day !== null && (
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
            <Figure label={t("pos.overview.returns")} value={formatEuro(figures.returnsTotal)} />
            <Figure
              label={t("pos.overview.cancellations", {
                count: figures.cancellationsCount,
                amount: formatEuro(figures.cancellationsTotal),
              })}
              value={formatEuro(figures.cancellationsTotal)}
            />
            <Figure
              label={t("pos.overview.discounts")}
              value={formatEuro(figures.discountsTotal)}
            />
            <Figure label={t("pos.overview.deposits")} value={formatEuro(figures.deposits)} />
            <Figure label={t("pos.overview.withdrawals")} value={formatEuro(figures.withdrawals)} />
            <Figure
              label={t("pos.overview.expected")}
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
                      {formatRate(total.taxRate)}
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
        <Pagination page={overview.page} pageCount={pageCount} onPageChange={setPage} />
      </section>
    </section>
  );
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
            <span className={tableStyles.badge}>{t("pos.tx.cancelled")}</span>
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
    </tr>
  );
}
