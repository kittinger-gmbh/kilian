import { Link } from "react-router";
import styles from "../../../components/ListTable.module.css";
import { t } from "../../../i18n/de";
import { CardTerminalStatusBadge } from "./cardTerminalStatus";
import type { CardTerminalDto } from "./useCardTerminals";

/**
 * Rows of the terminal list (ui-routes.md "Admin: terminal list"): Name (link to `/admin/kartenterminals/{id}`), Status
 * (badge with its text), Menüsperre and the assigned registers. One semantic table; below 768 px stacked cards via CSS.
 */
export function CardTerminalList({ terminals }: { terminals: readonly CardTerminalDto[] }) {
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{t("cardTerminals.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("cardTerminals.col.name")}</th>
          <th scope="col">{t("cardTerminals.col.status")}</th>
          <th scope="col">{t("cardTerminals.col.lock")}</th>
          <th scope="col">{t("cardTerminals.col.registers")}</th>
        </tr>
      </thead>
      <tbody>
        {terminals.map((terminal) => (
          <tr key={terminal.id}>
            <th scope="row" className={styles.name}>
              <span className={styles.nameText}>
                <Link className={styles.nameLink} to={`/admin/kartenterminals/${terminal.id}`}>
                  {terminal.name}
                </Link>
              </span>
            </th>
            <td data-label={t("cardTerminals.col.status")}>
              <CardTerminalStatusBadge status={terminal.status} />
            </td>
            <td data-label={t("cardTerminals.col.lock")}>
              {terminal.menuLock.active
                ? t("cardTerminals.lock.active")
                : terminal.menuLock.error === "unsupportedModel"
                  ? t("cardTerminals.lock.unsupported")
                  : t("cardTerminals.lock.inactive")}
            </td>
            <td data-label={t("cardTerminals.col.registers")}>
              {terminal.registers.length > 0
                ? terminal.registers.map((register) => register.name).join(", ")
                : "–"}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
