import type { ReactNode } from "react";
import { Link } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListTable.module.css";
import { formatPercentage } from "./formatPercentage";
import { rksvLetter, type RksvCategory } from "./rksv";
import { Badge } from "../../../components/Badge";

/** Minimal tax rate shape the list needs (compatible with the generated API type). */
export interface TaxRateListItem {
  id: string;
  percentage: number;
  isActive: boolean;
  proceedsAccountCount: number;
  etag: string;
  /** The RKSV category (feature 012); absent or `null` until assigned. */
  rksvCategory?: RksvCategory | null;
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
          <th scope="col">{t("taxRates.column.rksv")}</th>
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
              {!rate.isActive && <Badge>{t("common.status.inactive")}</Badge>}
            </th>
            <td data-label={t("taxRates.column.rksv")}>{rksvLetter(rate.rksvCategory) ?? "–"}</td>
            <td className={styles.numeric} data-label={t("taxRates.column.accounts")}>
              {rate.proceedsAccountCount}
            </td>
            <td className={styles.actions}>{renderActions?.(rate)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
