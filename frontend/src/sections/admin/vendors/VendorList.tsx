import type { ReactNode } from "react";
import { Link } from "react-router";
import { t } from "../../../i18n/de";
import { formatCalculationFactor } from "./calculationFactor";
import styles from "../../../components/ListTable.module.css";

/** Minimal vendor shape the list needs (compatible with the generated API type). */
export interface VendorListItem {
  id: string;
  name: string;
  calculationFactor: number;
  isActive: boolean;
  etag: string;
  /** Articles of this vendor that are active (the backend counts them). */
  activeArticleCount: number;
}

/**
 * Props:
 * - `vendors`: rows in the order given (the server sorts by name).
 * - Inactive rows show the "Deaktiviert" badge next to the name (same columns in every state).
 * - The name is a link to the details page `/admin/lieferanten/{id}` (needs a router).
 * - `renderActions`: optional per-row action buttons (rendered in the Aktionen cell).
 *
 * One semantic table; below 768 px the same markup is laid out as stacked cards via CSS.
 */
interface VendorListProps {
  vendors: readonly VendorListItem[];
  renderActions?: (vendor: VendorListItem) => ReactNode;
}

export function VendorList({ vendors, renderActions }: VendorListProps) {
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{t("vendors.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("vendors.column.name")}</th>
          <th scope="col" className={styles.numeric}>
            {t("vendors.column.factor")}
          </th>
          <th scope="col" className={styles.numeric}>
            {t("vendors.column.activeArticles")}
          </th>
          <th scope="col" className={styles.actionsHeader}>
            {t("vendors.column.actions")}
          </th>
        </tr>
      </thead>
      <tbody>
        {vendors.map((vendor) => (
          <tr key={vendor.id}>
            <th scope="row" className={styles.name}>
              <span className={styles.nameText}>
                <Link className={styles.nameLink} to={`/admin/lieferanten/${vendor.id}`}>
                  {vendor.name}
                </Link>
              </span>
              {!vendor.isActive && (
                <span className={styles.badge}>{t("vendors.status.inactive")}</span>
              )}
            </th>
            <td className={styles.numeric} data-label={t("vendors.column.factor")}>
              {formatCalculationFactor(vendor.calculationFactor)}
            </td>
            <td className={styles.numeric} data-label={t("vendors.column.activeArticles")}>
              {vendor.activeArticleCount.toLocaleString("de-DE")}
            </td>
            <td className={styles.actions}>{renderActions?.(vendor)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
