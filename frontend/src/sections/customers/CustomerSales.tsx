import { useEffect, useState } from "react";
import { Link } from "react-router";
import { Badge } from "../../components/Badge";
import { Collapsible } from "../../components/Collapsible";
import { formatDate, formatTime } from "../../components/formatStamp";
import tableStyles from "../../components/ListTable.module.css";
import { ViewState } from "../../components/ViewState";
import { t } from "../../i18n/de";
import { Pagination } from "../../components/Pagination";
import { formatEuro } from "../../lib/formatEuro";
import articleStyles from "../articles/ArticleDetailsPage.module.css";
import { useCustomerApi } from "./useCustomers";
import type { CustomerSale, CustomerSalesPage } from "./types";

/** The sales per page (openapi `listCustomerSales`, FR-034). */
const PAGE_SIZE = 50;

interface SalesResult {
  key: string;
  page?: CustomerSalesPage;
  failed: boolean;
}

/** "Verkauf" or "Storno" (the kinds of the register journal). */
function kindText(sale: CustomerSale): string {
  return sale.kind === "sale" ? t("pos.kind.sale") : t("pos.kind.cancellation");
}

/**
 * The collapsible "Verkäufe" of the details page (ui-routes: count in the heading, table Datum/Uhrzeit, Kassa, Nr., Art, Summe,
 * Kundenrabatt, "Storniert" tag, 50 per page, rows open the receipt). The list is loaded on page load so the count is known.
 */
export function CustomerSales({
  customerId,
  refreshKey,
}: {
  customerId: string;
  refreshKey: string;
}) {
  const { sales } = useCustomerApi();
  const [page, setPage] = useState(1);
  const [attempt, setAttempt] = useState(0);
  const requestKey = `${customerId}:${page}:${refreshKey}:${attempt}`;
  const [result, setResult] = useState<SalesResult | null>(null);

  useEffect(() => {
    let active = true;
    sales(customerId, page).then(
      (data) => {
        if (active) setResult({ key: requestKey, page: data, failed: false });
      },
      () => {
        if (active) setResult({ key: requestKey, failed: true });
      },
    );
    return () => {
      active = false;
    };
  }, [sales, customerId, page, requestKey]);

  // The result is shown only for the request that is current; until then the section is loading.
  const current = result?.key === requestKey ? result : null;
  const loaded = current?.page;
  const total = loaded ? Number(loaded.total) : null;
  const title =
    total === null
      ? t("customers.sales.title")
      : t("customers.sales.heading", { count: String(total) });

  return (
    <Collapsible title={title}>
      {!current && <ViewState kind="loading" />}
      {current?.failed && (
        <ViewState
          kind="error"
          text={t("customers.sales.loadFailed")}
          onRetry={() => setAttempt((value) => value + 1)}
        />
      )}
      {loaded && total === 0 && <p className={articleStyles.muted}>{t("customers.sales.empty")}</p>}
      {loaded && total !== null && total > 0 && (
        <>
          <table className={tableStyles.table}>
            <caption className={tableStyles.visuallyHidden}>{t("customers.sales.title")}</caption>
            <thead>
              <tr>
                <th scope="col">{t("customers.sales.column.date")}</th>
                <th scope="col">{t("customers.sales.column.register")}</th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("customers.sales.column.number")}
                </th>
                <th scope="col">{t("customers.sales.column.kind")}</th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("customers.sales.column.total")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("customers.sales.column.discount")}
                </th>
              </tr>
            </thead>
            <tbody>
              {loaded.items.map((sale) => {
                const when = `${formatDate(sale.recordedAt)} ${formatTime(sale.recordedAt)}`;
                return (
                  <tr key={sale.id}>
                    <td
                      className={tableStyles.labelled}
                      data-label={t("customers.sales.column.date")}
                    >
                      <Link to={`/kassa/${sale.register.id}/buchungen/${sale.id}`}>{when}</Link>
                    </td>
                    <td
                      className={tableStyles.labelled}
                      data-label={t("customers.sales.column.register")}
                    >
                      {sale.register.name}
                    </td>
                    <td
                      className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                      data-label={t("customers.sales.column.number")}
                    >
                      {sale.number}
                    </td>
                    <td
                      className={tableStyles.labelled}
                      data-label={t("customers.sales.column.kind")}
                    >
                      {kindText(sale)}
                      {sale.cancelled && (
                        <>
                          {" "}
                          <Badge>{t("pos.tx.cancelled")}</Badge>
                        </>
                      )}
                    </td>
                    <td
                      className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                      data-label={t("customers.sales.column.total")}
                    >
                      {formatEuro(Number(sale.total))}
                    </td>
                    <td
                      className={`${tableStyles.labelled} ${tableStyles.numeric}`}
                      data-label={t("customers.sales.column.discount")}
                    >
                      {formatEuro(Number(sale.customerDiscount))}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
          <Pagination page={page} pageCount={Math.ceil(total / PAGE_SIZE)} onPageChange={setPage} />
        </>
      )}
    </Collapsible>
  );
}
