import type { ReactNode } from "react";
import { Link } from "react-router";
import { Badge } from "../../components/Badge";
import { PencilIcon, PrinterIcon } from "../../components/Icons";
import rowStyles from "../../components/RowActionButton.module.css";
import tableStyles from "../../components/ListTable.module.css";
import { ariaSortOf, type SortState } from "../../components/sortState";
import { t } from "../../i18n/de";
import { groupCardNumber } from "./cardNumber";
import styles from "./CustomerTable.module.css";
import type { CustomerSortKey, CustomerSummary } from "./types";

interface CustomerTableProps {
  customers: readonly CustomerSummary[];
  sort: SortState<CustomerSortKey> | undefined;
  /** The filter row under the column headers (desktop and tablet). */
  filterRow?: ReactNode;
  busy: boolean;
  /** Bearbeiten (`customers.edit`) on active customers. */
  canEdit: boolean;
  /** Kundenkarte drucken (`labels.print`) on active customers. */
  canPrint: boolean;
}

/** The status badge after the name: deactivated or anonymised; an active customer has none. */
function StatusBadge({ status }: { status: CustomerSummary["status"] }) {
  if (status === "deactivated") return <Badge>{t("common.status.inactive")}</Badge>;
  if (status === "anonymised") return <Badge>{t("customers.status.anonymised")}</Badge>;
  return null;
}

/** "Gold (10 %)" for a level, an empty cell without one. */
function levelText(level: CustomerSummary["discountLevel"]): string {
  return level
    ? t("customers.level.option", {
        name: level.name,
        percent: String(Number(level.percent)).replace(".", ","),
      })
    : "";
}

/**
 * The customer table (`/kunden`): one semantic table; below 768 px the same markup is laid out as cards (data-labels).
 * The name links to the details page. Bearbeiten and Kundenkarte drucken are offered on active customers only.
 */
export function CustomerTable({
  customers,
  sort,
  filterRow,
  busy,
  canEdit,
  canPrint,
}: CustomerTableProps) {
  const showActions = canEdit || canPrint;
  return (
    <table className={tableStyles.table} aria-busy={busy || undefined}>
      <caption className={tableStyles.visuallyHidden}>{t("customers.list.title")}</caption>
      <thead>
        <tr>
          <th scope="col" aria-sort={ariaSortOf(sort, "name")}>
            {t("customers.column.name")}
          </th>
          <th scope="col" aria-sort={ariaSortOf(sort, "address")}>
            {t("customers.column.address")}
          </th>
          <th scope="col" aria-sort={ariaSortOf(sort, "email")}>
            {t("customers.column.email")}
          </th>
          <th scope="col" aria-sort={ariaSortOf(sort, "phone")}>
            {t("customers.column.phone")}
          </th>
          <th scope="col" aria-sort={ariaSortOf(sort, "discountLevel")}>
            {t("customers.column.discountLevel")}
          </th>
          <th scope="col" aria-sort={ariaSortOf(sort, "cardNumber")}>
            {t("customers.column.cardNumber")}
          </th>
          <th scope="col" className={styles.actionsHeader}>
            {t("common.column.actions")}
          </th>
        </tr>
        {filterRow}
      </thead>
      <tbody>
        {customers.map((customer) => {
          const active = customer.status === "active";
          return (
            <tr key={customer.id}>
              <td className={tableStyles.name}>
                <span className={tableStyles.nameText}>
                  <Link className={tableStyles.nameLink} to={`/kunden/${customer.id}`}>
                    {customer.displayName}
                  </Link>
                </span>
                <StatusBadge status={customer.status} />
              </td>
              <td className={tableStyles.labelled} data-label={t("customers.column.address")}>
                {customer.street || customer.houseNumber ? (
                  <span className={styles.block}>
                    {`${customer.street ?? ""} ${customer.houseNumber ?? ""}`.trim()}
                  </span>
                ) : null}
                {customer.plz || customer.place ? (
                  <span className={styles.block}>
                    {`${customer.plz ?? ""} ${customer.place ?? ""}`.trim()}
                  </span>
                ) : null}
              </td>
              <td className={tableStyles.labelled} data-label={t("customers.column.email")}>
                {customer.email ?? ""}
              </td>
              <td className={tableStyles.labelled} data-label={t("customers.column.phone")}>
                {customer.phone ?? ""}
              </td>
              <td className={tableStyles.labelled} data-label={t("customers.column.discountLevel")}>
                {levelText(customer.discountLevel)}
              </td>
              <td className={tableStyles.labelled} data-label={t("customers.column.cardNumber")}>
                {customer.cardNumber ? groupCardNumber(customer.cardNumber) : ""}
              </td>
              <td className={`${tableStyles.actions} ${styles.actions}`}>
                {showActions && active && canEdit && (
                  <Link
                    to={`/kunden/${customer.id}/bearbeiten`}
                    className={rowStyles.button}
                    data-tone="info"
                    aria-label={t("customers.action.edit.label", { name: customer.displayName })}
                    title={t("customers.action.edit")}
                  >
                    <PencilIcon />
                    <span className={tableStyles.visuallyHidden}>{t("customers.action.edit")}</span>
                  </Link>
                )}
                {showActions && active && canPrint && (
                  // Printing the card is wired with the card label dialog (US6); until then the action is unavailable.
                  <button
                    type="button"
                    tabIndex={0}
                    className={rowStyles.button}
                    data-tone="info"
                    data-disabled="true"
                    aria-disabled="true"
                    aria-label={t("customers.action.printCard.label", {
                      name: customer.displayName,
                    })}
                    title={t("customers.action.printCard")}
                  >
                    <PrinterIcon />
                    <span className={tableStyles.visuallyHidden}>
                      {t("customers.action.printCard")}
                    </span>
                  </button>
                )}
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
