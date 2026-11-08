import { useId, useMemo, useState, type ReactNode } from "react";
import { FilterInput, FilterSelect } from "../../components/FilterControls";
import tableStyles from "../../components/ListTable.module.css";
import { t } from "../../i18n/de";
import type { EvaluationCriteria } from "./evaluationQuery";
import type { InventoryEvaluation } from "./types";
import styles from "./EvaluationFilters.module.css";

const factor = new Intl.NumberFormat("de-DE", {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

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

export interface EvaluationFilterProps {
  drafts: EvaluationDrafts;
  criteria: EvaluationCriteria;
  options: InventoryEvaluation["options"];
  onDraftChange: (field: keyof EvaluationDrafts, value: string) => void;
  onApply: (change: Partial<Omit<EvaluationCriteria, "page">>) => void;
}

/** The controls, one element per filter (named, not yet laid out); `stacked` gives them visible labels. */
function useFilterControls(
  { drafts, criteria, options, onDraftChange, onApply }: EvaluationFilterProps,
  stacked: boolean,
) {
  const vendorOptions = useMemo(
    () => options.vendors.map((vendor) => ({ value: vendor.id, label: vendor.name })),
    [options.vendors],
  );
  const factorOptions = useMemo(
    () =>
      options.calculationFactors.map((value) => ({
        value: String(value),
        label: factor.format(value),
      })),
    [options.calculationFactors],
  );
  const basisOptions = useMemo(
    () => [
      { value: "valuation", label: t("inventory.evaluation.basis.valuation") },
      { value: "buyingPrice", label: t("inventory.evaluation.basis.buyingPrice") },
    ],
    [],
  );
  const range = (field: RangeField, text: string, placeholder: string) => (
    <FilterInput
      stacked={stacked}
      text={text}
      placeholder={stacked ? undefined : placeholder}
      inputMode="decimal"
      value={drafts[field]}
      onChange={(event) => onDraftChange(field, event.target.value)}
    />
  );
  const from = t("inventory.evaluation.filter.from");
  const to = t("inventory.evaluation.filter.to");
  return {
    article: (
      <FilterInput
        stacked={stacked}
        text={t("inventory.evaluation.filter.article")}
        value={drafts.article}
        onChange={(event) => onDraftChange("article", event.target.value)}
      />
    ),
    vendor: (
      <FilterSelect
        stacked={stacked}
        text={t("inventory.evaluation.filter.vendor")}
        value={criteria.vendorId ?? ""}
        onChange={(value) => onApply({ vendorId: value || undefined })}
        options={vendorOptions}
        allLabel={t("inventory.evaluation.filter.vendor.all")}
      />
    ),
    factor: (
      <FilterSelect
        stacked={stacked}
        text={t("inventory.evaluation.filter.factor")}
        value={criteria.calculationFactor === undefined ? "" : String(criteria.calculationFactor)}
        onChange={(value) => onApply({ calculationFactor: value ? Number(value) : undefined })}
        options={factorOptions}
        allLabel={t("inventory.evaluation.filter.factor.all")}
      />
    ),
    basis: (
      <FilterSelect
        stacked={stacked}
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
    stockFrom: range("stockFrom", t("inventory.evaluation.filter.stockFrom"), from),
    stockTo: range("stockTo", t("inventory.evaluation.filter.stockTo"), to),
    countedFrom: range("countedFrom", t("inventory.evaluation.filter.countedFrom"), from),
    countedTo: range("countedTo", t("inventory.evaluation.filter.countedTo"), to),
    differenceFrom: range("differenceFrom", t("inventory.evaluation.filter.differenceFrom"), from),
    differenceTo: range("differenceTo", t("inventory.evaluation.filter.differenceTo"), to),
  };
}

/** The filter row of the table header (desktop and tablet): one cell per column, "von" over "bis". */
export function EvaluationFilterRow(props: EvaluationFilterProps) {
  const controls = useFilterControls(props, false);
  return (
    <tr className={tableStyles.filterRow}>
      <td>{controls.article}</td>
      <td />
      <td>{controls.vendor}</td>
      <td>{controls.factor}</td>
      <td>{controls.basis}</td>
      <td>
        <div className={styles.pair}>
          {controls.stockFrom}
          {controls.stockTo}
        </div>
      </td>
      <td>
        <div className={styles.pair}>
          {controls.countedFrom}
          {controls.countedTo}
        </div>
      </td>
      <td>
        <div className={styles.pair}>
          {controls.differenceFrom}
          {controls.differenceTo}
        </div>
      </td>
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
        {controls.factor}
        {controls.basis}
        {controls.stockFrom}
        {controls.stockTo}
        {controls.countedFrom}
        {controls.countedTo}
        {controls.differenceFrom}
        {controls.differenceTo}
        {extra}
      </div>
    </div>
  );
}
