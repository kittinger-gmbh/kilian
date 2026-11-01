import { useCallback, useEffect, useId, useState, type ReactNode } from "react";
import { Link, useLocation } from "react-router";
import { SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import tableStyles from "../../components/ListTable.module.css";
import listStyles from "../../components/ListPage.module.css";
import { formatDate, formatTime } from "../../components/formatStamp";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useIsPhone } from "../../shell/useIsPhone";
import { Pagination } from "../articles/Pagination";
import { formatQuantity } from "./formatQuantity";
import {
  filterCountOf,
  hasFilters,
  useMovementList,
  type MovementCriteria,
} from "./useMovementList";
import type {
  LocationRef,
  MovementReason,
  MovementType,
  StockMovementListItem,
  VendorRef,
} from "./types";
import styles from "./MovementListPage.module.css";

type Option = { id: string; name: string; isActive: boolean };

/** The reference lists of the filters, deactivated entries included (marked). */
interface FilterLists {
  settled: boolean;
  vendors: Option[];
  locations: Option[];
  reasons: Option[];
}

function useFilterLists(): FilterLists {
  const { api } = useResourceApi("/api/stock-movements");
  const [lists, setLists] = useState<FilterLists>({
    settled: false,
    vendors: [],
    locations: [],
    reasons: [],
  });
  useEffect(() => {
    const controller = new AbortController();
    const options = { signal: controller.signal };
    Promise.all([
      api.getJson<VendorRef[]>("/api/vendors", options),
      api.getJson<LocationRef[]>("/api/stock-locations", options),
      api.getJson<MovementReason[]>("/api/movement-reasons", options),
    ]).then(
      ([vendors, locations, reasons]) => {
        if (!controller.signal.aborted) {
          setLists({ settled: true, vendors, locations, reasons });
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted && !(error instanceof SessionExpiredError)) {
          setLists({ settled: true, vendors: [], locations: [], reasons: [] });
        }
      },
    );
    return () => controller.abort();
  }, [api]);
  return lists;
}

const labelOf = (option: Option) =>
  option.isActive ? option.name : t("stock.list.filter.inactive", { name: option.name });

/** Names joined with ", "; "—" when there are none. */
const namesOf = (items: readonly { name: string }[]) =>
  items.length > 0 ? items.map((item) => item.name).join(", ") : "—";

/** The filters: Status, Art, Grund, Lagerort, Lieferant; on phones behind a "Filter" button. */
function MovementFilters({
  criteria,
  lists,
  onApply,
  phone,
  filterCount,
}: {
  criteria: MovementCriteria;
  lists: FilterLists;
  onApply: (change: Partial<Record<keyof MovementCriteria, string | undefined>>) => void;
  phone: boolean;
  filterCount: number;
}) {
  const ids = useId();
  const panelId = `${ids}-panel`;
  const [open, setOpen] = useState(false);
  const field = (name: string) => `${ids}-${name}`;

  const fields = (
    <>
      <div className={styles.field}>
        <label htmlFor={field("status")}>{t("stock.list.filter.status")}</label>
        <select
          id={field("status")}
          value={criteria.status}
          onChange={(event) => onApply({ status: event.target.value })}
        >
          <option value="all">{t("stock.list.filter.all")}</option>
          <option value="open">{t("stock.list.filter.status.open")}</option>
          <option value="finalized">{t("stock.list.filter.status.finalized")}</option>
        </select>
      </div>
      <div className={styles.field}>
        <label htmlFor={field("type")}>{t("stock.list.filter.type")}</label>
        <select
          id={field("type")}
          value={criteria.type ?? "all"}
          onChange={(event) => onApply({ type: event.target.value })}
        >
          <option value="all">{t("stock.list.filter.all")}</option>
          <option value="delivery">{t("stock.type.delivery")}</option>
          <option value="transfer">{t("stock.type.transfer")}</option>
          <option value="correction">{t("stock.type.correction")}</option>
        </select>
      </div>
      <div className={styles.field}>
        <label htmlFor={field("reason")}>{t("stock.list.filter.reason")}</label>
        <select
          id={field("reason")}
          value={criteria.reasonId ?? "all"}
          onChange={(event) => onApply({ reasonId: event.target.value })}
        >
          <option value="all">{t("stock.list.filter.all")}</option>
          {lists.reasons.map((reason) => (
            <option key={reason.id} value={reason.id}>
              {labelOf(reason)}
            </option>
          ))}
        </select>
      </div>
      <div className={styles.field}>
        <label htmlFor={field("location")}>{t("stock.list.filter.location")}</label>
        <select
          id={field("location")}
          value={criteria.locationId ?? "all"}
          onChange={(event) => onApply({ locationId: event.target.value })}
        >
          <option value="all">{t("stock.list.filter.all")}</option>
          {lists.locations.map((location) => (
            <option key={location.id} value={location.id}>
              {labelOf(location)}
            </option>
          ))}
        </select>
      </div>
      <div className={styles.field}>
        <label htmlFor={field("vendor")}>{t("stock.list.filter.vendor")}</label>
        <select
          id={field("vendor")}
          value={criteria.vendorId ?? "all"}
          onChange={(event) => onApply({ vendorId: event.target.value })}
        >
          <option value="all">{t("stock.list.filter.all")}</option>
          {lists.vendors.map((vendor) => (
            <option key={vendor.id} value={vendor.id}>
              {labelOf(vendor)}
            </option>
          ))}
        </select>
      </div>
    </>
  );

  if (!phone) {
    return <div className={styles.filters}>{fields}</div>;
  }
  return (
    <div className={styles.disclosure}>
      <button
        type="button"
        className={styles.toggle}
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((current) => !current)}
      >
        {filterCount > 0
          ? t("stock.list.filter.toggle.count", { count: filterCount })
          : t("stock.list.filter.toggle")}
      </button>
      <div id={panelId} className={styles.panel} hidden={!open}>
        {fields}
      </div>
    </div>
  );
}

/** One table of movements. The open section adds the people who started and changed the drafts. */
function MovementTable({
  caption,
  items,
  open,
}: {
  caption: string;
  items: readonly StockMovementListItem[];
  open: boolean;
}) {
  return (
    <div className={styles.tableWrap}>
      <table className={tableStyles.table}>
        <caption className={tableStyles.visuallyHidden}>{caption}</caption>
        <thead>
          <tr>
            <th scope="col" className={styles.number}>
              {t("stock.list.column.number")}
            </th>
            <th scope="col" className={styles.date}>
              {t("stock.list.column.date")}
            </th>
            <th scope="col" className={styles.type}>
              {t("stock.list.column.type")}
            </th>
            <th scope="col">{t("stock.list.column.from")}</th>
            <th scope="col">{t("stock.list.column.to")}</th>
            <th scope="col">{t("stock.list.column.reason")}</th>
            <th scope="col" className={tableStyles.numeric}>
              {t("stock.list.column.quantity")}
            </th>
            {open && <th scope="col">{t("stock.list.column.startedBy")}</th>}
            {open && <th scope="col">{t("stock.list.column.changedBy")}</th>}
          </tr>
        </thead>
        <tbody>
          {items.map((item) => (
            <MovementRow key={item.id} item={item} open={open} />
          ))}
        </tbody>
      </table>
    </div>
  );
}

function MovementRow({ item, open }: { item: StockMovementListItem; open: boolean }) {
  const from = item.vendor?.name ?? namesOf(item.sources);
  const to = namesOf(item.destinations);
  return (
    <tr>
      <td className={`${tableStyles.name} ${styles.number}`}>
        <Link to={`/start/lagerbewegungen/${item.id}`} className={tableStyles.nameLink}>
          {item.number}
        </Link>
        {item.revertedBy && <span className={styles.reverted}> {t("stock.list.reverted")}</span>}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.date")}>
        {`${formatDate(item.date)} ${formatTime(item.date)}`}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.type")}>
        {t(`stock.type.${item.type as MovementType}`)}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.from")}>
        {from}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.to")}>
        {to}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.reason")}>
        {item.reason?.name ?? "—"}
      </td>
      <td className={tableStyles.numeric} data-label={t("stock.list.column.quantity")}>
        {formatQuantity(item.totalQuantity)}
      </td>
      {open && (
        <td className={tableStyles.labelled} data-label={t("stock.list.column.startedBy")}>
          {item.createdBy}
        </td>
      )}
      {open && (
        <td className={tableStyles.labelled} data-label={t("stock.list.column.changedBy")}>
          {item.lastChangedBy}
        </td>
      )}
    </tr>
  );
}

/**
 * The movement list (`/start/lagerbewegungen`, US7): the open drafts, then the finalized movements in pages, both with the filters
 * of the address. A reverted movement is marked "storniert".
 */
export function MovementListPage() {
  const location = useLocation();
  const phone = useIsPhone();
  const headingId = useId();
  const lists = useFilterLists();
  const { criteria, load, apply, setPage, reset, retry } = useMovementList();
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  const dismiss = useCallback(() => setMessage(null), []);

  const filtered = hasFilters(criteria);
  const resetButton = (
    <button type="button" className={styles.reset} onClick={reset}>
      {t("stock.list.filter.reset")}
    </button>
  );

  let body: ReactNode;
  if (load.status === "error") {
    body = (
      <div className={styles.error}>
        <p>
          {load.network
            ? t("error.network.body")
            : t("error.unexpected.body", { traceId: load.traceId ?? "-" })}
        </p>
        <button type="button" onClick={retry}>
          {t("error.retry")}
        </button>
      </div>
    );
  } else if (load.status === "loading") {
    body = <p>{t("loading")}</p>;
  } else {
    const { data } = load;
    const { finalized } = data;
    const matchCount = Number(finalized.matchCount);
    const nothing = data.open.length === 0 && matchCount === 0;
    const showFinalized = criteria.status !== "open";
    const countText =
      matchCount === 1
        ? t("stock.list.count.one")
        : t("stock.list.count.other", { count: matchCount });
    body = (
      <>
        {nothing ? (
          filtered ? (
            <div className={styles.state}>
              <p>{t("stock.list.noMatches")}</p>
              {resetButton}
            </div>
          ) : (
            <div className={styles.state}>
              <p>{t("stock.list.empty")}</p>
              <p className={styles.links}>
                <Link to="/start/lieferung">{t("nav.start.delivery")}</Link>
                <Link to="/start/umlagern">{t("nav.start.transfer")}</Link>
                <Link to="/start/korrektur">{t("nav.start.correction")}</Link>
              </p>
            </div>
          )
        ) : null}
        {data.open.length > 0 && criteria.status !== "finalized" && (
          <section aria-labelledby={`${headingId}-open`} className={styles.section}>
            <h2 id={`${headingId}-open`}>{t("stock.list.open", { count: data.open.length })}</h2>
            <MovementTable
              caption={t("stock.list.open", { count: data.open.length })}
              items={data.open}
              open
            />
          </section>
        )}
        {showFinalized && matchCount > 0 && (
          <section aria-labelledby={`${headingId}-finalized`} className={styles.section}>
            <h2 id={`${headingId}-finalized`}>{t("stock.list.finalized")}</h2>
            <p role="status" className={styles.count}>
              {countText}
            </p>
            <MovementTable
              caption={t("stock.list.finalized")}
              items={finalized.items}
              open={false}
            />
            <Pagination
              page={Number(finalized.page)}
              pageCount={Number(finalized.pageCount)}
              onPageChange={setPage}
            />
          </section>
        )}
      </>
    );
  }

  return (
    <section className={listStyles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("stock.movements.title")}</h1>
      <div className={styles.toolbar}>
        <MovementFilters
          criteria={criteria}
          lists={lists}
          onApply={apply}
          phone={phone}
          filterCount={filterCountOf(criteria)}
        />
        {filtered && resetButton}
      </div>
      {body}
      <StatusBar message={message} onDismiss={dismiss} />
    </section>
  );
}
