import { useCallback, useEffect, useId, useMemo, useState, type ReactNode } from "react";
import { Link, useLocation } from "react-router";
import { SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import { FilterSelect } from "../../components/FilterControls";
import { ArrowsLeftRightIcon, EyeIcon, PencilIcon, SearchIcon } from "../../components/Icons";
import tableStyles from "../../components/ListTable.module.css";
import rowStyles from "../../components/RowActionButton.module.css";
import listStyles from "../../components/ListPage.module.css";
import { formatDate, formatTime } from "../../components/formatStamp";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useIsPhone } from "../../shell/useIsPhone";
import { Pagination } from "../../components/Pagination";
import { formatQuantity } from "../../lib/formatQuantity";
import { movementRefName } from "./movementName";
import {
  filterCountOf,
  fromValueOf,
  hasFilters,
  useMovementList,
  type MovementChange,
  type MovementCriteria,
} from "./useMovementList";
import type { LocationRef, MovementReason, StockMovementListItem, VendorRef } from "./types";
import styles from "./MovementListPage.module.css";
import { ViewState } from "../../components/ViewState";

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

/** Names joined with ", "; "—" when there are none. */
const namesOf = (items: readonly { name: string }[]) =>
  items.length > 0 ? items.map((item) => item.name).join(", ") : "—";

const toOption = (option: Option) => ({
  value: option.id,
  label: option.name,
  isActive: option.isActive,
});

/** The filter controls, one element per filter (named, not yet laid out). */
function useFilterControls(
  criteria: MovementCriteria,
  lists: FilterLists,
  onApply: (change: MovementChange) => void,
  stacked: boolean,
) {
  const all = t("stock.list.filter.all");
  const typeOptions = useMemo(
    () => [
      { value: "delivery", label: t("stock.type.delivery") },
      { value: "transfer", label: t("stock.type.transfer") },
      { value: "correction", label: t("stock.type.correction") },
      { value: "sale", label: t("stock.type.sale") },
    ],
    [],
  );
  const reasonOptions = useMemo(() => lists.reasons.map(toOption), [lists.reasons]);
  const fromGroups = useMemo(
    () => [
      {
        label: t("stock.list.filter.group.locations"),
        options: lists.locations.map((location) => ({
          ...toOption(location),
          value: `location:${location.id}`,
        })),
      },
      {
        label: t("stock.list.filter.group.vendors"),
        options: lists.vendors.map((vendor) => ({
          ...toOption(vendor),
          value: `vendor:${vendor.id}`,
        })),
      },
    ],
    [lists.locations, lists.vendors],
  );
  const toOptions = useMemo(() => lists.locations.map(toOption), [lists.locations]);
  return {
    type: (
      <FilterSelect
        stacked={stacked}
        text={t("stock.list.filter.type")}
        value={criteria.type ?? "all"}
        onChange={(value) => onApply({ type: value })}
        options={typeOptions}
        allLabel={all}
        allValue="all"
      />
    ),
    reason: (
      <FilterSelect
        stacked={stacked}
        text={t("stock.list.filter.reason")}
        value={criteria.reasonId ?? "all"}
        onChange={(value) => onApply({ reasonId: value })}
        options={reasonOptions}
        allLabel={all}
        allValue="all"
      />
    ),
    from: (
      <FilterSelect
        stacked={stacked}
        text={t("stock.list.filter.from")}
        value={fromValueOf(criteria)}
        onChange={(value) => onApply({ from: value })}
        groups={fromGroups}
        allLabel={all}
        allValue="all"
      />
    ),
    to: (
      <FilterSelect
        stacked={stacked}
        text={t("stock.list.filter.to")}
        value={criteria.toLocationId ?? "all"}
        onChange={(value) => onApply({ to: value })}
        groups={[{ label: t("stock.list.filter.group.locations"), options: toOptions }]}
        allLabel={all}
        allValue="all"
      />
    ),
  };
}

interface FilterProps {
  criteria: MovementCriteria;
  lists: FilterLists;
  onApply: (change: MovementChange) => void;
}

/**
 * Desktop and tablet: the filter row, a table of its own with the colgroup of the movement tables (so
 * every control stands over its column, whichever sections are shown): Art, Von, Nach, Grund.
 */
function FilterRow({ criteria, lists, onApply }: FilterProps) {
  const controls = useFilterControls(criteria, lists, onApply, false);
  return (
    <table className={styles.filterTable} role="presentation">
      <MovementColumns />
      <tbody>
        <tr>
          <td />
          <td>{controls.type}</td>
          <td>{controls.from}</td>
          <td>{controls.to}</td>
          <td>{controls.reason}</td>
          <td />
          <td />
        </tr>
      </tbody>
    </table>
  );
}

/** Phones: all filters stacked behind a "Filter" button. */
function PhoneFilters({
  criteria,
  lists,
  onApply,
  filterCount,
}: FilterProps & { filterCount: number }) {
  const ids = useId();
  const panelId = `${ids}-panel`;
  const [open, setOpen] = useState(false);
  const controls = useFilterControls(criteria, lists, onApply, true);
  return (
    <div className={styles.disclosure}>
      <button
        type="button"
        tabIndex={0}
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
        {controls.type}
        {controls.reason}
        {controls.from}
        {controls.to}
      </div>
    </div>
  );
}

/** One set of column widths for the filter row and both movement tables, so they line up. */
function MovementColumns() {
  return (
    <colgroup>
      <col className={styles.date} />
      <col className={styles.type} />
      <col />
      <col />
      <col className={styles.reason} />
      <col className={styles.quantity} />
      <col className={styles.actionsColumn} />
    </colgroup>
  );
}

/** One table of movements; both sections have the same columns (only the date column is named per section). */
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
    <table className={tableStyles.table}>
      <caption className={tableStyles.visuallyHidden}>{caption}</caption>
      <colgroup>
        <col className={styles.date} />
        <col className={styles.type} />
        <col />
        <col />
        <col className={styles.reason} />
        <col className={styles.quantity} />
        <col className={styles.actionsColumn} />
      </colgroup>
      <thead>
        <tr>
          <th scope="col">
            {t(open ? "stock.list.column.created" : "stock.list.column.finalized")}
          </th>
          <th scope="col">{t("stock.list.column.type")}</th>
          <th scope="col">{t("stock.list.column.from")}</th>
          <th scope="col">{t("stock.list.column.to")}</th>
          <th scope="col">{t("stock.list.column.reason")}</th>
          <th scope="col" className={styles.quantityHeader}>
            {t("stock.list.column.quantity")}
          </th>
          <th scope="col" className={styles.actionsHeader}>
            {t("stock.list.column.actions")}
          </th>
        </tr>
      </thead>
      <tbody>
        {items.map((item) => (
          <MovementRow key={item.id} item={item} open={open} />
        ))}
      </tbody>
    </table>
  );
}

function MovementRow({ item, open }: { item: StockMovementListItem; open: boolean }) {
  const from = item.vendor?.name ?? namesOf(item.sources);
  const to = namesOf(item.destinations);
  const actionLabel = t(open ? "stock.list.action.edit.label" : "stock.list.action.view.label", {
    title: movementRefName(item),
  });
  return (
    <tr>
      <td
        className={tableStyles.name}
        data-label={t(open ? "stock.list.column.created" : "stock.list.column.finalized")}
      >
        <Link to={`/start/lagerbewegungen/${item.id}`} className={tableStyles.nameLink}>
          {`${formatDate(item.date)} ${formatTime(item.date)}`}
        </Link>
        {item.revertedBy && <span className={styles.reverted}> {t("stock.list.reverted")}</span>}
      </td>
      <td className={tableStyles.labelled} data-label={t("stock.list.column.type")}>
        {t(`stock.type.${item.type}`)}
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
      <td className={tableStyles.actions}>
        <Link
          to={`/start/lagerbewegungen/${item.id}`}
          className={rowStyles.button}
          data-tone={open ? "info" : "neutral"}
          aria-label={actionLabel}
          title={actionLabel}
        >
          {open ? <PencilIcon /> : <EyeIcon />}
        </Link>
      </td>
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
    <button type="button" tabIndex={0} className={styles.reset} onClick={reset}>
      {t("stock.list.filter.reset")}
    </button>
  );

  let body: ReactNode;
  if (load.status === "error") {
    body = (
      <ViewState
        kind="error"
        text={
          load.network
            ? t("error.network.body")
            : t("error.unexpected.body", { traceId: load.traceId ?? "-" })
        }
        onRetry={retry}
      />
    );
  } else if (load.status === "loading") {
    body = <ViewState kind="loading" />;
  } else {
    const { data } = load;
    const { finalized } = data;
    const matchCount = Number(finalized.matchCount);
    const nothing = data.open.length === 0 && matchCount === 0;
    const countText =
      matchCount === 1
        ? t("stock.list.count.one")
        : t("stock.list.count.other", { count: matchCount });
    body = (
      <>
        {nothing ? (
          filtered ? (
            <ViewState kind="noMatch" icon={SearchIcon} text={t("stock.list.noMatches")} />
          ) : (
            <ViewState
              kind="empty"
              icon={ArrowsLeftRightIcon}
              text={t("stock.list.empty")}
              action={
                <span className={styles.links}>
                  <Link to="/start/lieferung">{t("nav.start.delivery")}</Link>
                  <Link to="/start/umlagern">{t("nav.start.transfer")}</Link>
                  <Link to="/start/korrektur">{t("nav.start.correction")}</Link>
                </span>
              }
            />
          )
        ) : null}
        {data.open.length > 0 && (
          <section aria-labelledby={`${headingId}-open`} className={styles.section}>
            <h2 id={`${headingId}-open`}>{t("stock.list.open", { count: data.open.length })}</h2>
            <MovementTable
              caption={t("stock.list.open", { count: data.open.length })}
              items={data.open}
              open
            />
          </section>
        )}
        {matchCount > 0 && (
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
      {(phone || filtered) && (
        <div className={styles.toolbar}>
          {phone && (
            <PhoneFilters
              criteria={criteria}
              lists={lists}
              onApply={apply}
              filterCount={filterCountOf(criteria)}
            />
          )}
          {filtered && resetButton}
        </div>
      )}
      <div className={styles.scroll}>
        <div className={styles.inner}>
          {!phone && <FilterRow criteria={criteria} lists={lists} onApply={apply} />}
          {body}
        </div>
      </div>
      <StatusBar message={message} onDismiss={dismiss} />
    </section>
  );
}
