import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import type { DayFigures } from "./types";
import styles from "./DayCalculation.module.css";

const PLUS = "+";
const MINUS = "−";

interface Row {
  key: string;
  label: string;
  operator: string;
  amount: number;
}

/**
 * A row of the sum. `effect` is the signed effect on the cash balance; the operator follows its sign and the amount is
 * shown absolute, so the column always adds up. An effect of zero keeps the operator the row usually has.
 */
function row(key: string, label: string, effect: number, usual: string): Row {
  const operator = effect === 0 ? usual : effect < 0 ? MINUS : PLUS;
  return { key, label, operator, amount: Math.abs(effect) };
}

/**
 * The calculation of the expected cash balance (Soll-Kassastand) of a day: opening balance plus gross sales minus
 * cancellations minus card payments plus deposits minus withdrawals. The card row only shows on a day with card payments.
 */
export function DayCalculation({ figures }: { figures: DayFigures }) {
  const rows: Row[] = [
    // The sum starts here, so the opening balance carries no operator.
    {
      ...row("opening", t("pos.overview.openingBalance"), figures.openingBalance, PLUS),
      operator: "",
    },
    row("sales", t("pos.overview.turnover"), figures.salesGross, PLUS),
    row(
      "cancellations",
      t("pos.overview.cancellations", { count: figures.cancellationsCount }),
      figures.cancellationsGross,
      MINUS,
    ),
    ...(figures.cardTurnover !== 0
      ? [row("card", t("pos.closing.calc.card"), -figures.cardTurnover, MINUS)]
      : []),
    row("deposits", t("pos.overview.deposits"), figures.deposits, PLUS),
    row("withdrawals", t("pos.overview.withdrawals"), figures.withdrawals, MINUS),
  ];

  return (
    <table className={styles.calculation} aria-label={t("pos.closing.calc.title")}>
      <tbody>
        {rows.map((entry) => (
          <tr key={entry.key}>
            <td className={styles.operator}>{entry.operator}</td>
            <th scope="row" className={styles.label}>
              {entry.label}
            </th>
            <td className={styles.amount}>{formatEuro(entry.amount)}</td>
          </tr>
        ))}
      </tbody>
      <tfoot>
        <tr className={styles.total}>
          <td className={styles.operator}>=</td>
          <th scope="row" className={styles.label}>
            {t("pos.closing.calc.expected")}
          </th>
          <td className={styles.amount}>{formatEuro(figures.expectedBalance)}</td>
        </tr>
      </tfoot>
    </table>
  );
}
