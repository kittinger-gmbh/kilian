import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import type { DayFigures } from "./types";
import styles from "./DayCalculation.module.css";

const PLUS = "+";
const MINUS = "−";

interface Row {
  key: string;
  label: string;
  operator: string;
  amount: number;
  /** An intermediate sum: drawn with a rule above and shown signed. */
  subtotal?: boolean;
}

/**
 * A row of the sum. `effect` is the signed effect on the cash balance; the operator follows its sign and the amount is
 * shown absolute, so the column always adds up. An effect of zero keeps the operator the row usually has.
 */
function row(key: string, label: string, effect: number, usual: string): Row {
  const operator = effect === 0 ? usual : effect < 0 ? MINUS : PLUS;
  return { key, label, operator, amount: Math.abs(effect) };
}

/** A label with its number of entries ("Einlagen (2)"). */
const counted = (label: string, count: number) => `${label} (${count})`;

/**
 * The calculation of the expected cash balance (Soll-Kassastand) of a day: gross sales minus cancellations minus card
 * payments give the cash turnover (Barumsatz); opening balance plus Barumsatz plus deposits minus withdrawals give the
 * Soll-Kassastand. The card row only shows on a day with card payments. Every booking row names its number of entries.
 * The amounts on a Verrechnungskonto (feature 017) are no turnover but were paid: they have their own row after the
 * cancellations, only on a day with such lines.
 */
export function DayCalculation({
  figures,
  depositCount,
  withdrawalCount,
}: {
  figures: DayFigures;
  depositCount: number;
  withdrawalCount: number;
}) {
  // Computed from the rows above it, so the column adds up to the cent.
  const clearing = figures.clearingTotal;
  const cashTurnover =
    figures.salesGross + figures.cancellationsGross + (clearing ?? 0) - figures.cardTurnover;
  const rows: Row[] = [
    // The sum starts here, so the gross sales carry no operator.
    {
      ...row(
        "sales",
        counted(t("pos.overview.turnover"), figures.salesCount),
        figures.salesGross,
        PLUS,
      ),
      operator: "",
    },
    row(
      "cancellations",
      t("pos.overview.cancellations", { count: figures.cancellationsCount }),
      figures.cancellationsGross,
      MINUS,
    ),
    ...(clearing != null ? [row("clearing", t("pos.clearing.label"), clearing, PLUS)] : []),
    ...(figures.cardTurnover !== 0
      ? [
          row(
            "card",
            counted(t("pos.closing.calc.card"), figures.cardPayments.length),
            -figures.cardTurnover,
            MINUS,
          ),
        ]
      : []),
    {
      key: "cash",
      label: t("pos.closing.calc.cashTurnover"),
      operator: "=",
      amount: cashTurnover,
      subtotal: true,
    },
    row("opening", t("pos.overview.openingBalance"), figures.openingBalance, PLUS),
    row("deposits", counted(t("pos.overview.deposits"), depositCount), figures.deposits, PLUS),
    row(
      "withdrawals",
      counted(t("pos.overview.withdrawals"), withdrawalCount),
      figures.withdrawals,
      MINUS,
    ),
  ];

  return (
    <table className={styles.calculation} aria-label={t("pos.closing.calc.title")}>
      <tbody>
        {rows.map((entry) => (
          <tr key={entry.key} className={entry.subtotal ? styles.subtotal : undefined}>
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
