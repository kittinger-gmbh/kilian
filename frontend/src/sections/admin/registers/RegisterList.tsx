import type { ReactNode } from "react";
import { Link } from "react-router";
import styles from "../../../components/ListTable.module.css";
import { t } from "../../../i18n/de";
import { formatEuro } from "../../articles/formatEuro";
import { formatAccountLabel } from "../proceedsAccounts/accountNumber";
import type { RegisterDto } from "./types";

/**
 * One semantic table; below 768 px the same markup is laid out as stacked cards via CSS.
 * `renderActions` gives the icon-only row actions of the Aktionen cell (section 3 of the design guidelines).
 */
export function RegisterList({
  registers,
  renderActions,
}: {
  registers: readonly RegisterDto[];
  renderActions?: (register: RegisterDto) => ReactNode;
}) {
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{t("registers.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("registers.col.name")}</th>
          <th scope="col" className={styles.secondary}>
            {t("registers.col.location")}
          </th>
          <th scope="col" className={styles.secondary}>
            {t("registers.col.account")}
          </th>
          <th scope="col" className={styles.numeric}>
            {t("registers.col.balance")}
          </th>
          <th scope="col">{t("registers.col.status")}</th>
          <th scope="col" className={styles.actionsHeader}>
            {t("registers.col.actions")}
          </th>
        </tr>
      </thead>
      <tbody>
        {registers.map((register) => (
          <tr key={register.id}>
            <th scope="row" className={styles.name}>
              <span className={styles.nameText}>
                <Link className={styles.nameLink} to={`/admin/kassen/${register.id}`}>
                  {register.name}
                </Link>
              </span>
            </th>
            <td className={styles.labelled} data-label={t("registers.col.location")}>
              <span className={styles.nameText}>{register.location.name}</span>
            </td>
            <td className={styles.labelled} data-label={t("registers.col.account")}>
              <span className={styles.nameText}>
                {formatAccountLabel(Number(register.account.accountNumber), register.account.name)}
              </span>
            </td>
            <td className={styles.numeric} data-label={t("registers.col.balance")}>
              {formatEuro(Number(register.balance))}
            </td>
            <td className={styles.labelled} data-label={t("registers.col.status")}>
              {t(register.isActive ? "registers.status.active" : "registers.status.inactive")}
            </td>
            <td className={styles.actions}>{renderActions?.(register)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
