import { useCallback, useEffect, useId, useMemo, useState } from "react";
import { Link, useLocation, useNavigate, useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { ViewState } from "../../components/ViewState";
import listStyles from "../../components/ListPage.module.css";
import toolbarStyles from "../../components/ListToolbar.module.css";
import { PlusIcon } from "../../components/Icons";
import { useSortAnnouncement } from "../../components/useSortAnnouncement";
import type { SortState } from "../../components/sortState";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { useIsPhone } from "../../shell/useIsPhone";
import { Pagination } from "../../components/Pagination";
import { CustomerFilterRow, CustomerFilters } from "./CustomerFilters";
import { CustomerTable } from "./CustomerTable";
import tableStyles from "../../components/ListTable.module.css";
import { useCustomerListStore, type CustomerFilterKey } from "./customerListStore";
import { useCustomerApi, useDiscountLevelOptions, type CustomerListPageData } from "./useCustomers";
import type { CustomerSortKey, CustomerSummary } from "./types";
import { CardLabelDialog } from "./CardLabelDialog";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { handedOver } from "../articles/handedOver";
import { labelSentToText } from "../labels/labelTexts";
import styles from "./CustomerListPage.module.css";
import { formatCount } from "./countText";

/** The page number of the address (`?page=`); anything that is not a positive whole number is page 1. */
function pageOf(value: string | null): number {
  const page = Number(value);
  return Number.isInteger(page) && page >= 1 ? page : 1;
}

/** The last answer, with the request it belongs to: while the current request differs, the list is loading. */
interface LoadState {
  requestKey: string | null;
  data: CustomerListPageData | null;
  error: { network: boolean; traceId?: string } | null;
}

/**
 * The customer list (`/kunden`): column filters, the level dropdown, the switch and the sort are kept in memory
 * (`customerListStore`); only `page` is in the address.
 */
export function CustomerListPage() {
  const store = useCustomerListStore();
  const { filters, includeInactive, sort, direction } = store;
  const { query } = useCustomerApi();
  const { hasPermission } = useSession();
  const phone = useIsPhone();
  const levels = useDiscountLevelOptions();
  const [searchParams, setSearchParams] = useSearchParams();
  const page = pageOf(searchParams.get("page"));
  const headingId = useId();
  const [attempt, setAttempt] = useState(0);
  // The customer whose card label dialog is open, and the outcome message of the last card label print.
  const [printing, setPrinting] = useState<CustomerSummary | null>(null);
  // A message handed over by the details page (after a delete or a gone customer) is shown once.
  const location = useLocation();
  const navigate = useNavigate();
  const [message, setMessage] = useState<StatusMessage | null>(() => handedOver(location.state));
  const [state, setState] = useState<LoadState>({ requestKey: null, data: null, error: null });
  const requestKey = JSON.stringify([filters, includeInactive, sort, direction, page, attempt]);

  // The handed-over message is shown once: the address is replaced without it.
  useEffect(() => {
    if (handedOver(location.state)) {
      void navigate(`${location.pathname}${location.search}`, { replace: true, state: null });
    }
  }, [location, navigate]);

  useEffect(() => {
    document.title = `${t("customers.list.title")} – KILIAN`;
  }, []);

  useEffect(() => {
    const controller = new AbortController();
    query({ filters, includeInactive, sort, direction }, page, controller.signal).then(
      (data) => {
        setState({ requestKey, data, error: null });
      },
      (error: unknown) => {
        if (controller.signal.aborted || error instanceof SessionExpiredError) return;
        setState({
          requestKey,
          data: null,
          error: {
            network: error instanceof NetworkError,
            traceId: error instanceof ApiError ? error.traceId : undefined,
          },
        });
      },
    );
    return () => controller.abort();
  }, [query, filters, includeInactive, sort, direction, page, attempt, requestKey]);

  const { data, error } = state;
  // Until the answer of the current request is in, the list shows the previous answer as busy.
  const loading = state.requestKey !== requestKey;
  const ready = data !== null;
  const noCustomers = ready && data.totalAll === 0;
  const noMatches = ready && data.totalAll > 0 && data.total === 0;
  const filterCount = Object.values(filters).filter((value) => value !== "").length;
  const showReset = filterCount > 0;
  const canEdit = hasPermission("customers.edit");
  const canPrint = hasPermission("labels.print");

  const sortState = useMemo<SortState<CustomerSortKey> | undefined>(
    () => (sort === null ? undefined : { key: sort, dir: direction }),
    [sort, direction],
  );
  const columnOf = useCallback((key: CustomerSortKey) => t(`customers.column.${key}`), []);
  const sortMessage = useSortAnnouncement(sortState, columnOf, loading);

  /** The address keeps only `page`; a page of 1 is left out. */
  const goToPage = (next: number, replace = false) => {
    setSearchParams(
      (current) => {
        const params = new URLSearchParams(current);
        if (next <= 1) params.delete("page");
        else params.set("page", String(next));
        return params;
      },
      { replace },
    );
  };
  /** A changed filter, sort or switch starts again on the first page. */
  const restartPaging = () => {
    if (page !== 1) goToPage(1, true);
  };

  const setFilter = (key: CustomerFilterKey, value: string) => {
    store.setFilter(key, value);
    restartPaging();
  };
  const onSortChange = (next: SortState<CustomerSortKey> | undefined) => {
    store.setSort(next?.key ?? null, next?.dir ?? "asc");
    restartPaging();
  };
  const reset = () => {
    store.reset();
    restartPaging();
  };
  const onIncludeInactive = (value: boolean) => {
    store.setIncludeInactive(value);
    restartPaging();
  };

  const filterFields = {
    filters,
    levels: levels.status === "ready" ? levels.levels : [],
    sort: sortState,
    onFilterChange: setFilter,
    onSortChange,
  };
  const resetButton = (
    <button type="button" tabIndex={0} className={styles.reset} onClick={reset}>
      {t("customers.list.resetFilters")}
    </button>
  );

  return (
    <section className={listStyles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("customers.list.title")}</h1>
      <div className={toolbarStyles.listToolbar}>
        {phone && (
          <CustomerFilters
            {...filterFields}
            filterCount={filterCount}
            extra={showReset ? resetButton : undefined}
          />
        )}
        <label className={toolbarStyles.switch}>
          <input
            type="checkbox"
            role="switch"
            aria-checked={includeInactive}
            checked={includeInactive}
            onChange={(event) => onIncludeInactive(event.target.checked)}
          />
          <span>{t("customers.list.showInactive")}</span>
        </label>
        {!phone && showReset && <div className={toolbarStyles.extra}>{resetButton}</div>}
        {canEdit && !noCustomers && (
          <Link
            to="/kunden/neu"
            className={toolbarStyles.addButton}
            aria-label={t("customers.add")}
            title={t("customers.add")}
          >
            <PlusIcon />
            <span className={toolbarStyles.addLabel}>{t("customers.add")}</span>
          </Link>
        )}
      </div>
      {error ? (
        <ViewState
          kind="error"
          text={
            error.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: error.traceId ?? "-" })
          }
          onRetry={() => setAttempt((current) => current + 1)}
        />
      ) : !ready ? (
        <ViewState kind="loading" />
      ) : noCustomers ? (
        <ViewState
          kind="empty"
          text={t("customers.list.empty")}
          action={
            canEdit ? (
              <Link to="/kunden/neu" className={styles.link}>
                {t("customers.add")}
              </Link>
            ) : undefined
          }
        />
      ) : (
        <>
          <p role="status" className={tableStyles.visuallyHidden}>
            {sortMessage}
          </p>
          <p role="status" className={styles.count}>
            {formatCount(data.total, data.totalAll)}
          </p>
          <CustomerTable
            customers={data.items}
            sort={sortState}
            busy={loading}
            canEdit={canEdit}
            canPrint={canPrint}
            onPrint={(customer) => setPrinting(customer)}
            filterRow={phone ? undefined : <CustomerFilterRow {...filterFields} />}
          />
          {noMatches ? (
            <p>{t("customers.list.noMatches")}</p>
          ) : (
            data.pageSize > 0 &&
            Math.ceil(data.total / data.pageSize) > 1 && (
              <Pagination
                page={page}
                pageCount={Math.ceil(data.total / data.pageSize)}
                onPageChange={(next) => goToPage(next)}
              />
            )
          )}
        </>
      )}
      {printing && (
        <CardLabelDialog
          customerId={printing.id}
          customerName={printing.displayName}
          cardNumber={printing.cardNumber ?? ""}
          onClose={() => setPrinting(null)}
          onPrinted={(result) => {
            setPrinting(null);
            setMessage({
              tone: "success",
              text: labelSentToText(result.labelCount, result.customerName, result.printerName),
            });
          }}
        />
      )}
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
