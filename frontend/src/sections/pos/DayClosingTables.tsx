import { Link } from "react-router";
import { Badge } from "../../components/Badge";
import { Collapsible } from "../../components/Collapsible";
import tableStyles from "../../components/ListTable.module.css";
import { Pagination } from "../../components/Pagination";
import { formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { ClearingTaxRow } from "./ClearingTaxRow";
import { formatEuro } from "../../lib/formatEuro";
import { formatRate } from "./posFormat";
import { ReceiptPrintButton } from "./ReceiptPrintButton";
import { euros, optionalEuro, paymentMethodText } from "./dayClosingFormat";
import styles from "./DayClosingPage.module.css";
import type { DayFigures, RegisterOverview, RegisterTransaction, TransactionKind } from "./types";

const KIND_KEY: Record<
  TransactionKind,
  "pos.kind.sale" | "pos.kind.cancellation" | "pos.kind.deposit" | "pos.kind.withdrawal"
> = {
  sale: "pos.kind.sale",
  cancellation: "pos.kind.cancellation",
  deposit: "pos.kind.deposit",
  withdrawal: "pos.kind.withdrawal",
};

/** The link to the details of a transaction, labelled with its number. */
function DetailsLink({
  registerId,
  transaction,
}: {
  registerId: string;
  transaction: RegisterTransaction;
}) {
  return (
    <Link
      className={styles.numberLink}
      to={`/kassa/${encodeURIComponent(registerId)}/buchungen/${encodeURIComponent(transaction.id)}`}
    >
      {transaction.number}
    </Link>
  );
}

/** The header cell of the print column (quiet icon button per row, feature 012). */
function PrintHead() {
  return (
    <th scope="col" className={styles.actionHead}>
      <span className={tableStyles.visuallyHidden}>{t("common.column.actions")}</span>
    </th>
  );
}

/** The row's quiet icon button "Beleg {Nr} drucken" / "Belegkopie {Nr} drucken" (spec FR-028); the outcome is in the status bar. */
function PrintCell({
  transaction,
  onPrint,
}: {
  transaction: RegisterTransaction;
  onPrint: (transactionId: string) => void;
}) {
  return (
    <td
      className={`${tableStyles.actions} ${styles.actionCell}`}
      data-label={t("common.column.actions")}
    >
      <ReceiptPrintButton
        number={transaction.number}
        print={transaction.print}
        onPrint={() => onPrint(transaction.id)}
      />
    </td>
  );
}

/** The collapsed turnover per tax rate of the day. */
export function TaxTotalsCollapsible({ figures }: { figures: DayFigures }) {
  return (
    <Collapsible title={t("pos.overview.taxTable")}>
      <table className={tableStyles.table} aria-label={t("pos.overview.taxTable")}>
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
          {figures.clearingTotal != null && <ClearingTaxRow gross={figures.clearingTotal} />}
        </tbody>
      </table>
    </Collapsible>
  );
}

/** The receipts of the page (sales and cancellations) with the sums of the whole day and the page links. */
export function ReceiptsCollapsible({
  registerId,
  overview,
  figures,
  pageCount,
  onPageChange,
  onPrint,
  defaultOpen,
}: {
  registerId: string;
  overview: RegisterOverview;
  figures: DayFigures | null;
  pageCount: number;
  onPageChange: (page: number) => void;
  onPrint: (transactionId: string) => void;
  /** Open at first (the link "Belege nicht gedruckt" opens the section). */
  defaultOpen?: boolean;
}) {
  return (
    <Collapsible
      title={`${t("pos.closing.receipts")} (${overview.totalCount})`}
      defaultOpen={defaultOpen}
    >
      {overview.transactions.length === 0 ? (
        <p className={styles.cardsEmpty}>{t("pos.closing.section.empty")}</p>
      ) : (
        <>
          <table className={tableStyles.table} aria-label={t("pos.closing.receipts")}>
            <colgroup>
              <col className={styles.colNumber} />
              <col className={styles.colTime} />
              <col />
              <col className={styles.colAmount} />
              <col className={styles.colAmount} />
              <col className={styles.colAmount} />
              <col />
              <col />
              <col className={styles.colAction} />
            </colgroup>
            <thead>
              <tr>
                <th scope="col">{t("pos.tx.number")}</th>
                <th scope="col">{t("pos.tx.time")}</th>
                <th scope="col">{t("pos.tx.kind")}</th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.tx.amount")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.overview.returns")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("pos.overview.discounts")}
                </th>
                <th scope="col">{t("pos.tx.person")}</th>
                <th scope="col">{t("pos.tx.paymentMethod")}</th>
                <PrintHead />
              </tr>
            </thead>
            <tbody>
              {overview.transactions.map((transaction) => (
                <tr key={transaction.id}>
                  <td data-label={t("pos.tx.number")}>
                    <DetailsLink registerId={registerId} transaction={transaction} />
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
                    {optionalEuro(transaction.total ?? transaction.amount)}
                  </td>
                  <td
                    className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                    data-label={t("pos.overview.returns")}
                  >
                    {optionalEuro(transaction.returnsTotal)}
                  </td>
                  <td
                    className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                    data-label={t("pos.overview.discounts")}
                  >
                    {optionalEuro(transaction.discountsTotal)}
                  </td>
                  <td className={tableStyles.labelled} data-label={t("pos.tx.person")}>
                    {transaction.recordedBy}
                  </td>
                  <td className={tableStyles.labelled} data-label={t("pos.tx.paymentMethod")}>
                    {paymentMethodText(transaction.paymentMethod)}
                  </td>
                  <PrintCell transaction={transaction} onPrint={onPrint} />
                </tr>
              ))}
            </tbody>
            {figures !== null && (
              // The sums of the whole day, not of this page (the list is paged). The amounts of the rows include those on a
              // Verrechnungskonto, which the turnover leaves out (feature 017).
              <tfoot>
                <tr>
                  <th scope="row" colSpan={3}>
                    {t("pos.closing.receipts.total")}
                  </th>
                  <td className={tableStyles.numeric} data-label={t("pos.tx.amount")}>
                    {formatEuro(figures.grossTurnover + (figures.clearingTotal ?? 0))}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.overview.returns")}>
                    {formatEuro(figures.returnsTotal)}
                  </td>
                  <td className={tableStyles.numeric} data-label={t("pos.overview.discounts")}>
                    {formatEuro(figures.discountsTotal)}
                  </td>
                  <td colSpan={2} />
                </tr>
              </tfoot>
            )}
          </table>
          <Pagination page={overview.page} pageCount={pageCount} onPageChange={onPageChange} />
        </>
      )}
    </Collapsible>
  );
}

/** The card payments of the day with their terminal and receipt numbers and the card total. */
export function CardPaymentsCollapsible({ figures }: { figures: DayFigures }) {
  return (
    <Collapsible
      title={`${t("pos.closing.cards.title")} (${figures.cardPayments.length}) · ${formatEuro(figures.cardTurnover)}`}
      className={styles.cards}
    >
      <p className={styles.hint}>{t("pos.closing.cards.hint")}</p>
      {figures.cardPayments.length === 0 ? (
        <p className={styles.cardsEmpty}>{t("pos.closing.cards.empty")}</p>
      ) : (
        <table className={tableStyles.table} aria-label={t("pos.closing.cards.title")}>
          <colgroup>
            <col className={styles.colTime} />
            <col className={styles.colNumber} />
            <col />
            <col className={styles.colAmount} />
            <col />
            <col />
          </colgroup>
          <thead>
            <tr>
              <th scope="col">{t("pos.closing.cards.time")}</th>
              <th scope="col">{t("pos.closing.cards.number")}</th>
              <th scope="col">{t("pos.closing.cards.kind")}</th>
              <th scope="col" className={tableStyles.numeric}>
                {t("pos.closing.cards.amount")}
              </th>
              <th scope="col">{t("pos.closing.cards.terminal")}</th>
              <th scope="col">{t("pos.closing.cards.receipt")}</th>
            </tr>
          </thead>
          <tbody>
            {figures.cardPayments.map((payment) => (
              <tr key={`${payment.kind}-${payment.number}`}>
                <td className={tableStyles.labelled} data-label={t("pos.closing.cards.time")}>
                  {formatTime(payment.recordedAt)}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.closing.cards.number")}>
                  {payment.number}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.closing.cards.kind")}>
                  {payment.kind === "cancellation"
                    ? t("pos.kind.cancellation")
                    : t("pos.kind.sale")}
                </td>
                <td
                  className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                  data-label={t("pos.closing.cards.amount")}
                >
                  {formatEuro(payment.amount)}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.closing.cards.terminal")}>
                  {payment.terminalName}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.closing.cards.receipt")}>
                  {payment.transactionCode ?? "–"}
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row" colSpan={3}>
                {t("pos.closing.cards.total")}
              </th>
              <td className={tableStyles.numeric}>{formatEuro(figures.cardTurnover)}</td>
              <td colSpan={2} />
            </tr>
          </tfoot>
        </table>
      )}
    </Collapsible>
  );
}

/** A collapsed list of deposits or withdrawals of the day with their count and sum in the title. */
export function MovementCollapsible({
  registerId,
  title,
  items,
  onPrint,
}: {
  registerId: string;
  title: string;
  items: RegisterTransaction[];
  onPrint: (transactionId: string) => void;
}) {
  const sum = items.reduce((total, item) => total + item.amount, 0);
  return (
    <Collapsible title={`${title} (${items.length}) · ${euros(Math.round(sum * 100))}`}>
      {items.length === 0 ? (
        <p className={styles.cardsEmpty}>{t("pos.closing.section.empty")}</p>
      ) : (
        <table className={tableStyles.table} aria-label={title}>
          <thead>
            <tr>
              <th scope="col">{t("pos.tx.number")}</th>
              <th scope="col">{t("pos.tx.time")}</th>
              <th scope="col" className={tableStyles.numeric}>
                {t("pos.tx.amount")}
              </th>
              <th scope="col">{t("pos.tx.reason")}</th>
              <th scope="col">{t("pos.tx.person")}</th>
              <PrintHead />
            </tr>
          </thead>
          <tbody>
            {items.map((transaction) => (
              <tr key={transaction.id}>
                <td data-label={t("pos.tx.number")}>
                  <DetailsLink registerId={registerId} transaction={transaction} />
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.tx.time")}>
                  {formatTime(transaction.recordedAt)}
                </td>
                <td
                  className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                  data-label={t("pos.tx.amount")}
                >
                  {formatEuro(transaction.amount)}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.tx.reason")}>
                  {transaction.reason ?? "–"}
                </td>
                <td className={tableStyles.labelled} data-label={t("pos.tx.person")}>
                  {transaction.recordedBy}
                </td>
                <PrintCell transaction={transaction} onPrint={onPrint} />
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Collapsible>
  );
}
