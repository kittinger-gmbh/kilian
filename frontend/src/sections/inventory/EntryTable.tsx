import type { ReactNode } from "react";
import { Link } from "react-router";
import tableStyles from "../../components/ListTable.module.css";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { formatQuantity } from "../stock/formatQuantity";
import type { InventoryEntry } from "./types";
import styles from "./InventoryCapturePage.module.css";

export interface EntryTableProps {
  entries: readonly InventoryEntry[];
  /** Rows marked "Neu" (just scanned). */
  newIds: ReadonlySet<string>;
  /** `true` for an open run: shows the "Aktionen" column. */
  showActions: boolean;
  /** The cell content of the "Aktionen" column: the page passes the edit and delete buttons. */
  renderActions?: (entry: InventoryEntry) => ReactNode;
  busy?: boolean;
}

/** Anzahl × Bewertung, rounded to whole cents so binary fractions never show up. */
export function totalValue(quantity: number, valuation: number): number {
  return Math.round(quantity * Math.round(valuation * 100)) / 100;
}

/** The entries of a run, newest first: read-only columns of the capture page (UI contract "Entries table"). */
export function EntryTable({ entries, newIds, showActions, renderActions, busy }: EntryTableProps) {
  return (
    <table className={tableStyles.table} aria-busy={busy || undefined}>
      <caption className={tableStyles.visuallyHidden}>
        {t("inventory.capture.entries.title")}
      </caption>
      <thead>
        <tr>
          <th scope="col">{t("inventory.capture.column.article")}</th>
          <th scope="col" className={styles.vendor}>
            {t("inventory.capture.column.vendor")}
          </th>
          <th scope="col" className={`${tableStyles.numeric} ${styles.price}`}>
            {t("inventory.capture.column.buyingPrice")}
          </th>
          <th scope="col" className={`${tableStyles.numeric} ${styles.valuation}`}>
            {t("inventory.capture.column.valuation")}
          </th>
          <th scope="col" className={`${tableStyles.numeric} ${styles.quantity}`}>
            {t("inventory.capture.column.quantity")}
          </th>
          <th scope="col" className={`${tableStyles.numeric} ${styles.total}`}>
            {t("inventory.capture.column.total")}
          </th>
          {showActions && (
            <th scope="col" className={tableStyles.actionsHeader}>
              {t("inventory.capture.column.actions")}
            </th>
          )}
        </tr>
      </thead>
      <tbody>
        {entries.map((entry) => (
          <tr key={entry.id}>
            <td className={tableStyles.name}>
              <span className={tableStyles.nameText}>
                <Link
                  className={tableStyles.nameLink}
                  to={`/artikelverwaltung/artikel/${entry.article.id}`}
                >
                  {entry.article.name}
                </Link>
              </span>
              {!entry.article.isActive && (
                <span className={tableStyles.badge}>{t("common.status.inactive")}</span>
              )}
              {newIds.has(entry.id) && (
                <span className={`${tableStyles.badge} ${styles.newBadge}`}>
                  {t("inventory.capture.new")}
                </span>
              )}
            </td>
            <td className={tableStyles.labelled} data-label={t("inventory.capture.column.vendor")}>
              {entry.vendor.name}
            </td>
            <td
              className={tableStyles.numeric}
              data-label={t("inventory.capture.column.buyingPrice")}
            >
              {formatEuro(entry.buyingPrice)}
            </td>
            <td
              className={`${tableStyles.numeric} ${tableStyles.hasAmount}`}
              data-label={t("inventory.capture.column.valuation")}
            >
              <span className={tableStyles.amountCell}>
                {entry.isValuationAdjusted && (
                  <span className={tableStyles.badge}>{t("inventory.capture.adjusted")}</span>
                )}
                <span className={tableStyles.amount}>{formatEuro(entry.valuation)}</span>
              </span>
            </td>
            <td className={tableStyles.numeric} data-label={t("inventory.capture.column.quantity")}>
              {formatQuantity(entry.quantity)}
            </td>
            <td className={tableStyles.numeric} data-label={t("inventory.capture.column.total")}>
              {formatEuro(totalValue(entry.quantity, entry.valuation))}
            </td>
            {showActions && (
              <td
                className={tableStyles.actions}
                data-label={t("inventory.capture.column.actions")}
              >
                {renderActions?.(entry)}
              </td>
            )}
          </tr>
        ))}
      </tbody>
    </table>
  );
}
