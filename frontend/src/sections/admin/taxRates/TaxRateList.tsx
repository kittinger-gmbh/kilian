import type { ReactNode } from "react";
import { Link } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListTable.module.css";
import { formatPercentage } from "./formatPercentage";

/** Minimal tax rate shape the list needs (compatible with the generated API type). */
export interface TaxRateListItem {
  id: string;
  percentage: number;
  isActive: boolean;
  proceedsAccountCount: number;
  etag: string;
}

interface TaxRateListProps {
  rates: readonly TaxRateListItem[];
  renderActions?: (rate: TaxRateListItem) => ReactNode;
}

/** One semantic table; below 768 px the same markup is laid out as stacked cards via CSS. */
export function TaxRateList({ rates, renderActions }: TaxRateListProps) {
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{t("taxRates.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("taxRates.column.rate")}</th>
          <th scope="col" className={styles.numeric}>
            {t("taxRates.column.accounts")}
          </th>
          <th scope="col" className={styles.actionsHeader}>
            {t("common.column.actions")}
          </th>
        </tr>
      </thead>
      <tbody>
        {rates.map((rate) => (
          <tr key={rate.id}>
            <th scope="row" className={styles.name}>
              <span className={styles.nameText}>
                <Link className={styles.nameLink} to={`/admin/steuersaetze/${rate.id}`}>
                  {formatPercentage(rate.percentage)}
                </Link>
              </span>
              {!rate.isActive && (
                <span className={styles.badge}>{t("common.status.inactive")}</span>
              )}
            </th>
            <td className={styles.numeric} data-label={t("taxRates.column.accounts")}>
              {rate.proceedsAccountCount}
            </td>
            <td className={styles.actions}>
              <div className={styles.actionGroup}>{renderActions?.(rate)}</div>
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
