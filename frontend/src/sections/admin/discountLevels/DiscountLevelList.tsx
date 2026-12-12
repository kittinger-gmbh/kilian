import { Link } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListTable.module.css";
import { Badge } from "../../../components/Badge";
import { formatPercent } from "./discountLevelFormat";
import type { DiscountLevelItem } from "./discountLevelResource";

/**
 * Rows in the order given (the server sorts by name). The name links to `/admin/rabattstufen/{id}`;
 * the default level carries the "Standard" badge. One semantic table; below 768 px the same markup
 * is laid out as stacked cards via CSS.
 */
export function DiscountLevelList({ levels }: { levels: readonly DiscountLevelItem[] }) {
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{t("discountLevels.list.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("discountLevels.column.name")}</th>
          <th scope="col" className={styles.numeric}>
            {t("discountLevels.column.percent")}
          </th>
          <th scope="col" className={styles.numeric}>
            {t("discountLevels.column.customers")}
          </th>
        </tr>
      </thead>
      <tbody>
        {levels.map((level) => (
          <tr key={level.id}>
            <th scope="row" className={styles.name}>
              <span className={styles.nameText}>
                <Link className={styles.nameLink} to={`/admin/rabattstufen/${level.id}`}>
                  {level.name}
                </Link>
              </span>
              {level.isDefault && <Badge>{t("discountLevels.badge.default")}</Badge>}
            </th>
            <td className={styles.numeric} data-label={t("discountLevels.column.percent")}>
              {formatPercent(level.percent)}
            </td>
            <td className={styles.numeric} data-label={t("discountLevels.column.customers")}>
              {level.customerCount.toLocaleString("de-DE")}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
