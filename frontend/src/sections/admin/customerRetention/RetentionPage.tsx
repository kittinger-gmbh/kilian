import { useId } from "react";
import { Link } from "react-router";
import { formatDate } from "../../../components/formatStamp";
import { ListIcon } from "../../../components/Icons";
import listStyles from "../../../components/ListPage.module.css";
import tableStyles from "../../../components/ListTable.module.css";
import { ViewState } from "../../../components/ViewState";
import { t } from "../../../i18n/de";
import type { RetentionDueItem } from "../../customers/types";
import { useRetentionDue } from "./useRetentionDue";

/** A calendar date from the API ("2029-03-05") as the German form "05.03.2029". */
function germanDate(iso: string): string {
  const [year, month, day] = iso.split("-");
  return `${day}.${month}.${year}`;
}

/** The due customers in the order the server gives (by due date): name, last sale, due date and the action. */
function RetentionTable({ items }: { items: readonly RetentionDueItem[] }) {
  return (
    <table className={tableStyles.table}>
      <caption className={tableStyles.visuallyHidden}>{t("customers.retention.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("customers.retention.column.customer")}</th>
          <th scope="col">{t("customers.retention.column.lastSale")}</th>
          <th scope="col">{t("customers.retention.column.dueOn")}</th>
          <th scope="col">{t("customers.retention.column.action")}</th>
        </tr>
      </thead>
      <tbody>
        {items.map(({ customer, dueOn, action }) => (
          <tr key={customer.id}>
            <td data-label={t("customers.retention.column.customer")}>
              <Link to={`/kunden/${encodeURIComponent(customer.id)}`}>{customer.displayName}</Link>
            </td>
            <td data-label={t("customers.retention.column.lastSale")}>
              {customer.lastSaleAt ? formatDate(customer.lastSaleAt) : "—"}
            </td>
            <td data-label={t("customers.retention.column.dueOn")}>{germanDate(dueOn)}</td>
            <td data-label={t("customers.retention.column.action")}>
              {t(
                action === "anonymise"
                  ? "customers.retention.action.anonymise"
                  : "customers.retention.action.delete",
              )}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** `/admin/kunden-aufbewahrung`: the customers whose retention period ends within 30 days (FR-046b). */
export function RetentionPage() {
  const { state, retry } = useRetentionDue();
  const headingId = useId();

  return (
    <section className={listStyles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("customers.retention.title")}</h1>
      <p className={listStyles.hint}>{t("customers.retention.intro")}</p>
      {state.status === "loading" && <ViewState kind="loading" />}
      {state.status === "error" && (
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={retry}
        />
      )}
      {state.status === "ready" &&
        (state.items.length === 0 ? (
          <ViewState kind="empty" icon={ListIcon} text={t("customers.retention.empty")} />
        ) : (
          <RetentionTable items={state.items} />
        ))}
    </section>
  );
}
