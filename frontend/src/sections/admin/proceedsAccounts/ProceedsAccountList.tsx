import type { ReactNode } from "react";
import { Link } from "react-router";
import styles from "../../../components/ListTable.module.css";
import { t } from "../../../i18n/de";
import { formatPercentage } from "../taxRates/formatPercentage";
import { formatAccountLabel, kindLabel, type AccountKind } from "./accountNumber";

/** Minimal account shape the list needs (compatible with the API type of `./types`). */
export interface ProceedsAccountListItem {
  id: string;
  accountNumber: number;
  name: string;
  kind: AccountKind;
  taxRate: { id: string; percentage: number; isActive: boolean } | null;
  isActive: boolean;
  categoryCount: number;
  etag: string;
}

interface ProceedsAccountListProps {
  accounts: readonly ProceedsAccountListItem[];
  renderActions?: (account: ProceedsAccountListItem) => ReactNode;
}

/** One semantic table; below 768 px the same markup is laid out as stacked cards via CSS. */
export function ProceedsAccountList({ accounts, renderActions }: ProceedsAccountListProps) {
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{t("accounts.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("proceedsAccounts.column.account")}</th>
          <th scope="col" className={styles.secondary}>
            {t("accounts.col.type")}
          </th>
          <th scope="col" className={styles.secondary}>
            {t("proceedsAccounts.column.taxRate")}
          </th>
          <th scope="col" className={styles.numeric}>
            {t("proceedsAccounts.column.categories")}
          </th>
          <th scope="col" className={styles.actionsHeader}>
            {t("common.column.actions")}
          </th>
        </tr>
      </thead>
      <tbody>
        {accounts.map((account) => (
          <tr key={account.id}>
            <th scope="row" className={styles.name}>
              <span className={styles.nameText}>
                <Link className={styles.nameLink} to={`/admin/konten/${account.id}`}>
                  {formatAccountLabel(account.accountNumber, account.name)}
                </Link>
              </span>
              {!account.isActive && (
                <span className={styles.badge}>{t("common.status.inactive")}</span>
              )}
            </th>
            <td className={styles.labelled} data-label={t("accounts.col.type")}>
              <span className={styles.nameText}>{kindLabel(account.kind)}</span>
            </td>
            <td className={styles.labelled} data-label={t("proceedsAccounts.column.taxRate")}>
              {account.taxRate ? (
                <>
                  <span className={styles.nameText}>
                    {formatPercentage(account.taxRate.percentage)}
                  </span>
                  {!account.taxRate.isActive && (
                    <span className={styles.badge}>{t("common.status.inactive")}</span>
                  )}
                </>
              ) : (
                <span>–</span>
              )}
            </td>
            <td className={styles.numeric} data-label={t("proceedsAccounts.column.categories")}>
              {account.categoryCount}
            </td>
            <td className={styles.actions}>{renderActions?.(account)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
