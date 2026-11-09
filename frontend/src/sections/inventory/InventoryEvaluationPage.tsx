import { useCallback, useEffect, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { SegmentedControl } from "../../components/SegmentedControl";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { orderedRange } from "../../components/rangeText";
import { ariaSortOf } from "../../components/sortState";
import { useSortAnnouncement } from "../../components/useSortAnnouncement";
import listStyles from "../../components/ListPage.module.css";
import tableStyles from "../../components/ListTable.module.css";
import { t } from "../../i18n/de";
import { useIsPhone } from "../../shell/useIsPhone";
import { formatEuro } from "../articles/formatEuro";
import { Pagination } from "../articles/Pagination";
import { formatQuantity, formatSignedQuantity } from "../stock/formatQuantity";
import {
  EvaluationFilterDisclosure,
  EvaluationFilterRow,
  evaluationColumnName,
  type EvaluationDrafts,
} from "./EvaluationFilters";
import {
  parseEvaluationCriteria,
  type EvaluationCriteria,
  type EvaluationView,
} from "./evaluationQuery";
import { EanCell } from "./EanCell";
import { EvaluationActions } from "./EvaluationActions";
import type { EvaluationSortKey } from "./evaluationQuery";
import { formatSignedEuro, formatStock } from "./formatSigned";
import { InventoryRunHeader } from "./InventoryRunHeader";
import { runName } from "./inventoryTexts";
import type { EvaluationRow, EvaluationSummary, InventoryEvaluation } from "./types";
import { useEvaluation } from "./useEvaluation";
import { useInventoryRun } from "./useInventoryRun";
import styles from "./InventoryEvaluationPage.module.css";

const DEBOUNCE_MS = 300;
const EMPTY_DRAFTS: EvaluationDrafts = {
  article: "",
  stockFrom: "",
  stockTo: "",
  countedFrom: "",
  countedTo: "",
  differenceFrom: "",
  differenceTo: "",
};
const RANGE_FIELDS = [
  "stockFrom",
  "stockTo",
  "countedFrom",
  "countedTo",
  "differenceFrom",
  "differenceTo",
] as const;

type TextCriteria = Pick<EvaluationCriteria, "article" | (typeof RANGE_FIELDS)[number]>;

const numberText = (value: number | undefined) =>
  value === undefined ? "" : String(value).replace(".", ",");

function toDrafts(criteria: EvaluationCriteria): EvaluationDrafts {
  return {
    article: criteria.article ?? "",
    stockFrom: numberText(criteria.stockFrom),
    stockTo: numberText(criteria.stockTo),
    countedFrom: numberText(criteria.countedFrom),
    countedTo: numberText(criteria.countedTo),
    differenceFrom: numberText(criteria.differenceFrom),
    differenceTo: numberText(criteria.differenceTo),
  };
}

/** The criteria the drafts stand for; unusable text counts as not set and a reversed range is swapped. */
function draftCriteria(drafts: EvaluationDrafts): TextCriteria {
  const params = new URLSearchParams();
  params.set("article", drafts.article);
  for (const field of RANGE_FIELDS) {
    params.set(field, drafts[field].trim().replace(",", "."));
  }
  const parsed = parseEvaluationCriteria(params);
  return {
    article: parsed.article,
    stockFrom: parsed.stockFrom,
    stockTo: parsed.stockTo,
    countedFrom: parsed.countedFrom,
    countedTo: parsed.countedTo,
    differenceFrom: parsed.differenceFrom,
    differenceTo: parsed.differenceTo,
  };
}

const sameText = (a: TextCriteria, b: TextCriteria) =>
  a.article === b.article && RANGE_FIELDS.every((field) => a[field] === b[field]);

function summaryFigure(
  shown: EvaluationSummary,
  all: EvaluationSummary,
  field: keyof EvaluationSummary,
  format: (value: number) => string,
): string {
  return shown[field] === all[field]
    ? format(shown[field])
    : `${format(shown[field])} / ${format(all[field])}`;
}

/** The evaluation of a run (`/inventur/:id/auswertung`): summary, view, filters and the paged table. */
export function InventoryEvaluationPage() {
  const { id = "" } = useParams();
  const { state, reload: reloadRun, replace } = useInventoryRun(id);
  const evaluation = useEvaluation(id);
  const { criteria, data, error, loading } = evaluation;
  const frozen = data?.frozen ?? false;
  const sortColumn = useCallback(
    (key: EvaluationSortKey) => evaluationColumnName(key, frozen),
    [frozen],
  );
  const sortMessage = useSortAnnouncement(criteria.sort, sortColumn, loading);
  const phone = useIsPhone();
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const countRef = useRef<HTMLParagraphElement>(null);
  // Set when the person changes the page; the count line takes focus once that page is shown.
  const focusCount = useRef(false);

  const run = state.status === "ready" ? state.run : null;
  const title = run ? t("inventory.evaluation.pageTitle", { name: runName(run) }) : null;
  useEffect(() => {
    if (title) {
      document.title = `${title} – KILIAN`;
    }
  }, [title]);

  useEffect(() => {
    if (focusCount.current && !loading && data) {
      focusCount.current = false;
      countRef.current?.focus();
      countRef.current?.scrollIntoView?.({ block: "start" });
    }
  }, [data, loading]);

  // The text fields are debounced; selects and the view apply at once together with the pending text.
  const [drafts, setDrafts] = useState<EvaluationDrafts>(() => toDrafts(criteria));
  const typed = draftCriteria(drafts);
  const urlText = draftCriteria(toDrafts(criteria));
  const [seenUrlText, setSeenUrlText] = useState(urlText);
  if (!sameText(seenUrlText, urlText)) {
    // The address changed: by this page (the drafts already say the same) or from outside (back, a link).
    setSeenUrlText(urlText);
    if (!sameText(typed, urlText)) {
      setDrafts(toDrafts(criteria));
    }
  }

  const { update } = evaluation;
  useEffect(() => {
    if (sameText(typed, urlText)) {
      return;
    }
    const timer = window.setTimeout(() => update(typed), DEBOUNCE_MS);
    return () => window.clearTimeout(timer);
    // `typed` and `urlText` are new objects on every render; their content is what matters.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [JSON.stringify(typed), JSON.stringify(urlText), update]);

  const onDraftChange = useCallback(
    (field: keyof EvaluationDrafts, value: string) =>
      setDrafts((current) => ({ ...current, [field]: value })),
    [],
  );
  /** A range typed the wrong way round is put in order when its popover closes. */
  const onRangeClose = useCallback((range: "stock" | "counted" | "difference") => {
    setDrafts((current) => {
      const [from, to] = orderedRange(current[`${range}From`], current[`${range}To`]);
      return { ...current, [`${range}From`]: from, [`${range}To`]: to };
    });
  }, []);
  const onApply = (change: Partial<Omit<EvaluationCriteria, "page">>) =>
    update({ ...typed, ...change });
  const onReset = () => {
    setDrafts(EMPTY_DRAFTS);
    evaluation.resetFilters();
  };
  const changePage = (page: number) => {
    focusCount.current = true;
    evaluation.setPage(page);
  };

  const filterCount = [
    typed.article,
    criteria.vendorId,
    criteria.valueBasis,
    ...RANGE_FIELDS.map((field) => typed[field]),
  ].filter((value) => value !== undefined).length;

  if (state.status === "gone") {
    return (
      <section className={listStyles.page}>
        <h1>{t("inventory.evaluation.title")}</h1>
        <p>{t("inventory.evaluation.notOpen")}</p>
        <p>
          <Link to="/inventur" className={styles.link}>
            {t("inventory.evaluation.notOpen.link")}
          </Link>
        </p>
      </section>
    );
  }
  if (state.status === "error") {
    return (
      <section className={listStyles.page}>
        <h1>{t("inventory.evaluation.title")}</h1>
        <div className={listStyles.error}>
          <p>
            {state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })}
          </p>
          <button type="button" onClick={reloadRun}>
            {t("error.retry")}
          </button>
        </div>
      </section>
    );
  }

  const resetButton = (
    <button type="button" className={styles.reset} onClick={onReset}>
      {t("inventory.evaluation.filter.reset")}
    </button>
  );
  const filterProps = data && {
    drafts,
    criteria,
    options: data.options,
    frozen: data.frozen,
    onDraftChange,
    onRangeClose,
    onApply,
  };

  return (
    <section className={listStyles.page} aria-label={title ?? t("inventory.evaluation.title")}>
      {run ? (
        <InventoryRunHeader
          run={run}
          tab="evaluation"
          onChanged={replace}
          onReload={reloadRun}
          onMessage={setMessage}
        />
      ) : (
        <h1>{t("inventory.evaluation.title")}</h1>
      )}
      {run && (
        <EvaluationActions
          run={run}
          onChanged={replace}
          onReload={reloadRun}
          onRefreshEvaluation={evaluation.reload}
          onMessage={setMessage}
        />
      )}
      {error ? (
        <div className={listStyles.error}>
          <p>
            {error.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: error.traceId ?? "-" })}
          </p>
          <div className={styles.errorActions}>
            <button type="button" onClick={evaluation.reload}>
              {t("error.retry")}
            </button>
            {criteria.page > 1 || filterCount > 0 || criteria.view !== "all" ? resetButton : null}
          </div>
        </div>
      ) : !data || !run ? (
        <p>{t("loading")}</p>
      ) : (
        <>
          <Summary data={data} />
          <SegmentedControl<EvaluationView>
            label={t("inventory.evaluation.view")}
            value={criteria.view}
            onChange={(view) => onApply({ view })}
            options={[
              { value: "all", label: t("inventory.evaluation.view.all") },
              { value: "differences", label: t("inventory.evaluation.view.differences") },
              { value: "missing", label: t("inventory.evaluation.view.missing") },
            ]}
          />
          {phone && filterProps && (
            <EvaluationFilterDisclosure
              {...filterProps}
              filterCount={filterCount}
              extra={filterCount > 0 ? resetButton : undefined}
            />
          )}
          {!phone && <div className={styles.resetRow}>{resetButton}</div>}
          <p role="status" className={tableStyles.visuallyHidden}>
            {sortMessage}
          </p>
          <p ref={countRef} role="status" tabIndex={-1} className={styles.count}>
            {countText(data)}
          </p>
          <table className={tableStyles.table} aria-busy={loading || undefined}>
            <caption className={tableStyles.visuallyHidden}>
              {t("inventory.evaluation.caption")}
            </caption>
            <thead>
              <tr>
                <th scope="col" aria-sort={ariaSortOf(criteria.sort, "article")}>
                  {t("inventory.evaluation.column.article")}
                </th>
                <th scope="col" className={styles.ean}>
                  {t("inventory.evaluation.column.ean")}
                </th>
                <th
                  scope="col"
                  className={styles.vendor}
                  aria-sort={ariaSortOf(criteria.sort, "vendor")}
                >
                  {t("inventory.evaluation.column.vendor")}
                </th>
                <th
                  scope="col"
                  className={`${tableStyles.numeric} ${styles.value}`}
                  aria-sort={ariaSortOf(criteria.sort, "value")}
                >
                  {t("inventory.evaluation.column.value")}
                </th>
                <th
                  scope="col"
                  className={`${tableStyles.numeric} ${styles.quantity}`}
                  aria-sort={ariaSortOf(criteria.sort, "stock")}
                >
                  {t(
                    data.frozen
                      ? "inventory.evaluation.column.stockOld"
                      : "inventory.evaluation.column.stock",
                  )}
                </th>
                <th
                  scope="col"
                  className={`${tableStyles.numeric} ${styles.quantity}`}
                  aria-sort={ariaSortOf(criteria.sort, "counted")}
                >
                  {t(
                    data.frozen
                      ? "inventory.evaluation.column.stockNew"
                      : "inventory.evaluation.column.counted",
                  )}
                </th>
                <th
                  scope="col"
                  className={`${tableStyles.numeric} ${styles.quantity}`}
                  aria-sort={ariaSortOf(criteria.sort, "difference")}
                >
                  {t(
                    data.frozen
                      ? "inventory.evaluation.column.correction"
                      : "inventory.evaluation.column.difference",
                  )}
                </th>
              </tr>
              {!phone && filterProps && <EvaluationFilterRow {...filterProps} />}
            </thead>
            <tbody>
              {data.rows.map((row) => (
                <Row key={row.article.id} row={row} frozen={data.frozen} />
              ))}
            </tbody>
          </table>
          {data.matchCount === 0 && (
            <p>
              {t(
                data.totalCount === 0
                  ? "inventory.evaluation.empty"
                  : "inventory.evaluation.noMatches",
              )}
            </p>
          )}
          <Pagination page={data.page} pageCount={data.pageCount} onPageChange={changePage} />
        </>
      )}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}

/** "38 von 120 Artikeln", with "Seite x von y" when there are several pages. */
function countText(data: InventoryEvaluation): string {
  const text = t("inventory.evaluation.count", {
    match: data.matchCount,
    total: data.totalCount,
  });
  return data.pageCount > 1
    ? `${text} · ${t("articles.count.page", { page: data.page, pageCount: data.pageCount })}`
    : text;
}

/** The four figures, each "shown / all" (one value when both are the same). */
function Summary({ data }: { data: InventoryEvaluation }) {
  const { shown, all } = data.summary;
  const items: [string, string][] = [
    [
      t("inventory.evaluation.summary.articles"),
      summaryFigure(shown, all, "articleCount", formatQuantity),
    ],
    [
      t("inventory.evaluation.summary.countedValue"),
      summaryFigure(shown, all, "countedValue", formatEuro),
    ],
    [
      t("inventory.evaluation.summary.stockValue"),
      summaryFigure(shown, all, "stockValue", formatEuro),
    ],
    [
      t("inventory.evaluation.summary.differenceValue"),
      summaryFigure(shown, all, "differenceValue", formatSignedEuro),
    ],
  ];
  return (
    <div role="group" aria-label={t("inventory.evaluation.summary")} className={styles.summary}>
      {items.map(([label, figure]) => (
        <div key={label} className={styles.figure}>
          <span className={styles.figureLabel}>{label}</span>
          <span className={styles.figureValue}>{figure}</span>
        </div>
      ))}
    </div>
  );
}

/** The Wert cell: the pill ("angepasst" or the basis) at the left, the unit value right-aligned. */
function ValueCell({ label, pill, unitValue }: { label: string; pill: string; unitValue: number }) {
  return (
    <td className={`${tableStyles.numeric} ${tableStyles.hasAmount}`} data-label={label}>
      <span className={tableStyles.amountCell}>
        <span className={tableStyles.badge}>{pill}</span>
        <span className={tableStyles.amount}>{formatEuro(unitValue)}</span>
      </span>
    </td>
  );
}

function Row({ row, frozen }: { row: EvaluationRow; frozen: boolean }) {
  const labels = frozen
    ? [
        t("inventory.evaluation.column.stockOld"),
        t("inventory.evaluation.column.stockNew"),
        t("inventory.evaluation.column.correction"),
      ]
    : [
        t("inventory.evaluation.column.stock"),
        t("inventory.evaluation.column.counted"),
        t("inventory.evaluation.column.difference"),
      ];
  const valueLabel = t("inventory.evaluation.column.value");
  const basisPill = t(`inventory.evaluation.basis.${row.valueBasis}`);
  const adjustedPill = t("inventory.capture.adjusted");
  const groups = row.valuations;
  // Two or more valuations are listed below the article; one adjusted valuation replaces the default in the Wert cell.
  const grouped = groups.length >= 2;
  const only = groups.length === 1 ? groups[0] : undefined;
  const single = only?.isAdjusted ? only : undefined;
  return (
    <>
      <tr className={grouped ? styles.groupHead : undefined}>
        <td className={tableStyles.name}>
          <span className={tableStyles.nameText}>
            <Link
              className={tableStyles.nameLink}
              to={`/artikelverwaltung/artikel/${row.article.id}`}
            >
              {row.article.name}
            </Link>
          </span>
          {!row.article.isActive && (
            <span className={tableStyles.badge}>{t("common.status.inactive")}</span>
          )}
          {row.article.manufacturerNumber && (
            <span className={styles.muted}>{row.article.manufacturerNumber}</span>
          )}
        </td>
        <EanCell eans={row.article.eans} label={t("inventory.evaluation.column.ean")} />
        <td className={tableStyles.labelled} data-label={t("inventory.evaluation.column.vendor")}>
          {row.vendor.name}
        </td>
        {grouped ? (
          <td className={styles.blank} />
        ) : (
          <ValueCell
            label={valueLabel}
            pill={single ? adjustedPill : basisPill}
            unitValue={single ? single.unitValue : row.unitValue}
          />
        )}
        <td className={tableStyles.numeric} data-label={labels[0]}>
          {formatStock(row.stock)}
        </td>
        {/* The sum of the counts of all valuations; bold when the valuations are listed below. */}
        <td
          className={grouped ? `${tableStyles.numeric} ${styles.total}` : tableStyles.numeric}
          data-label={labels[1]}
        >
          {formatStock(row.counted)}
        </td>
        <td className={tableStyles.numeric} data-label={labels[2]}>
          {formatSignedQuantity(row.difference)}
        </td>
      </tr>
      {grouped &&
        groups.map((group, index) => (
          <tr
            key={`${group.isAdjusted ? "a" : "d"}-${group.unitValue}`}
            className={
              index === groups.length - 1 ? `${styles.subRow} ${styles.lastSubRow}` : styles.subRow
            }
          >
            <td className={styles.subName}>
              <span className={tableStyles.visuallyHidden}>
                {t("inventory.evaluation.valuationGroup", {
                  name: row.article.name,
                  n: index + 1,
                  m: groups.length,
                })}
              </span>
            </td>
            <td className={styles.blank} />
            <td className={styles.blank} />
            <td className={styles.blank} />
            <ValueCell
              label={valueLabel}
              pill={group.isAdjusted ? adjustedPill : basisPill}
              unitValue={group.unitValue}
            />
            <td className={styles.blank} />
            <td className={tableStyles.numeric} data-label={labels[1]}>
              {formatStock(group.counted)}
            </td>
            <td className={styles.blank} />
          </tr>
        ))}
    </>
  );
}
