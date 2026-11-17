import { useId, useMemo, useState, type ReactNode } from "react";
import { FilterInput, FilterSelect } from "../../components/FilterControls";
import { RangeFilter } from "../../components/RangeFilter";
import { nextSort, stateOf } from "../../components/sortState";
import tableStyles from "../../components/ListTable.module.css";
import { t } from "../../i18n/de";
import type { EvaluationCriteria, EvaluationSortKey } from "./evaluationQuery";
import type { InventoryEvaluation } from "./types";
import styles from "./EvaluationFilters.module.css";

/** What the person typed into the text fields; written to the address after the debounce. */
export interface EvaluationDrafts {
  article: string;
  stockFrom: string;
  stockTo: string;
  countedFrom: string;
  countedTo: string;
  differenceFrom: string;
  differenceTo: string;
}

export type RangeField = Exclude<keyof EvaluationDrafts, "article">;

/** The column header text of a sortable column; a booked run names its stock columns differently. */
export function evaluationColumnName(key: EvaluationSortKey, frozen: boolean): string {
  switch (key) {
    case "stock":
      return t(
        frozen ? "inventory.evaluation.column.stockOld" : "inventory.evaluation.column.stock",
      );
    case "counted":
      return t(
        frozen ? "inventory.evaluation.column.stockNew" : "inventory.evaluation.column.counted",
      );
    case "difference":
      return t(
        frozen
          ? "inventory.evaluation.column.correction"
          : "inventory.evaluation.column.difference",
      );
    default:
      return t(`inventory.evaluation.column.${key}`);
  }
}

export interface EvaluationFilterProps {
  drafts: EvaluationDrafts;
  criteria: EvaluationCriteria;
  options: InventoryEvaluation["options"];
  /** A booked run: the sort buttons are named after its headers ("Bestand alt", "Bestand neu", "Korrektur"). */
  frozen?: boolean;
  onDraftChange: (field: keyof EvaluationDrafts, value: string) => void;
  /** A range popover has closed: a reversed range (von above bis) is put in order. */
  onRangeClose: (range: "stock" | "counted" | "difference") => void;
  onApply: (change: Partial<Omit<EvaluationCriteria, "page">>) => void;
}

/** The controls, one element per filter (named, not yet laid out); `stacked` gives them visible labels. */
function useFilterControls(
  {
    drafts,
    criteria,
    options,
    frozen = false,
    onDraftChange,
    onRangeClose,
    onApply,
  }: EvaluationFilterProps,
  stacked: boolean,
) {
  /** The sort button props of a column beside its filter (feature 008). */
  const sortOf = (key: EvaluationSortKey) => ({
    column: evaluationColumnName(key, frozen),
    state: stateOf(criteria.sort, key),
    onChange: () => onApply({ sort: nextSort(criteria.sort, key) }),
  });
  const vendorOptions = useMemo(
    () => options.vendors.map((vendor) => ({ value: vendor.id, label: vendor.name })),
    [options.vendors],
  );
  const basisOptions = useMemo(
    () => [
      { value: "valuation", label: t("inventory.evaluation.basis.valuation") },
      { value: "buyingPrice", label: t("inventory.evaluation.basis.buyingPrice") },
    ],
    [],
  );
  /** A from/to filter: one field with a popover in the filter row, two stacked inputs on phones (feature 008). */
  const range = (field: "stock" | "counted" | "difference") => (
    <RangeFilter
      stacked={stacked}
      onClose={() => onRangeClose(field)}
      text={t(`inventory.evaluation.filter.${field}`)}
      fromLabel={t(`inventory.evaluation.filter.${field}From`)}
      toLabel={t(`inventory.evaluation.filter.${field}To`)}
      inputMode="decimal"
      from={drafts[`${field}From`]}
      to={drafts[`${field}To`]}
      onFromChange={(value) => onDraftChange(`${field}From`, value)}
      onToChange={(value) => onDraftChange(`${field}To`, value)}
      sort={sortOf(field)}
    />
  );
  return {
    article: (
      <FilterInput
        stacked={stacked}
        sort={sortOf("article")}
        text={t("inventory.evaluation.filter.article")}
        value={drafts.article}
        onChange={(event) => onDraftChange("article", event.target.value)}
      />
    ),
    vendor: (
      <FilterSelect
        stacked={stacked}
        sort={sortOf("vendor")}
        text={t("inventory.evaluation.filter.vendor")}
        value={criteria.vendorId ?? ""}
        onChange={(value) => onApply({ vendorId: value || undefined })}
        options={vendorOptions}
        allLabel={t("inventory.evaluation.filter.vendor.all")}
      />
    ),
    basis: (
      <FilterSelect
        stacked={stacked}
        sort={sortOf("value")}
        text={t("inventory.evaluation.filter.basis")}
        value={criteria.valueBasis ?? ""}
        onChange={(value) =>
          onApply({
            valueBasis: value === "valuation" || value === "buyingPrice" ? value : undefined,
          })
        }
        options={basisOptions}
        allLabel={t("inventory.evaluation.filter.basis.all")}
      />
    ),
    stock: range("stock"),
    counted: range("counted"),
    difference: range("difference"),
  };
}

/** The filter row of the table header (desktop and tablet): one cell per column; a range is one field with a von/bis popover. */
export function EvaluationFilterRow(props: EvaluationFilterProps) {
  const controls = useFilterControls(props, false);
  return (
    <tr className={tableStyles.filterRow}>
      <td>{controls.article}</td>
      <td />
      <td>{controls.vendor}</td>
      <td>{controls.basis}</td>
      <td>{controls.stock}</td>
      <td>{controls.counted}</td>
      <td>{controls.difference}</td>
    </tr>
  );
}

interface EvaluationFilterDisclosureProps extends EvaluationFilterProps {
  /** The number of filters that are set (shown on the button). */
  filterCount: number;
  /** Shown inside the disclosure after the fields (the reset button). */
  extra?: ReactNode;
}

/** Phones (card layout): the filters stacked behind a "Filter (n)" button. */
export function EvaluationFilterDisclosure({
  filterCount,
  extra,
  ...props
}: EvaluationFilterDisclosureProps) {
  const panelId = `${useId()}-panel`;
  const [open, setOpen] = useState(false);
  const controls = useFilterControls(props, true);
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
          ? t("inventory.evaluation.filter.toggle.count", { count: filterCount })
          : t("inventory.evaluation.filter.toggle")}
      </button>
      <div id={panelId} className={styles.panel} hidden={!open}>
        {controls.article}
        {controls.vendor}
        {controls.basis}
        {controls.stock}
        {controls.counted}
        {controls.difference}
        {extra}
      </div>
    </div>
  );
}
