import { useId, useMemo, useState, type ChangeEvent, type ReactNode } from "react";
import { FilterInput, FilterSelect, type FilterSort } from "../../components/FilterControls";
import { t } from "../../i18n/de";
import { nextSort, stateOf, type SortState } from "../../components/sortState";
import type { SelectOption } from "../../components/SearchableSelect";
import tableStyles from "../../components/ListTable.module.css";
import disclosureStyles from "../articles/ArticleFilters.module.css";
import type { CustomerFilterKey } from "./customerListStore";
import type { CustomerFilters as Filters, CustomerSortKey, DiscountLevelResponse } from "./types";

interface FilterFieldsProps {
  filters: Filters;
  levels: readonly DiscountLevelResponse[];
  sort: SortState<CustomerSortKey> | undefined;
  onFilterChange: (key: CustomerFilterKey, value: string) => void;
  onSortChange: (next: SortState<CustomerSortKey> | undefined) => void;
}

/** The controls of the filter row, one element per column; `stacked` gives them visible labels (phones). */
function useFilterControls(
  { filters, levels, sort, onFilterChange, onSortChange }: FilterFieldsProps,
  stacked: boolean,
) {
  const levelOptions = useMemo<SelectOption[]>(
    () => [
      { value: "none", label: t("customers.filter.discountLevel.none") },
      ...levels.map((level) => ({
        value: level.id,
        label: t("customers.level.option", {
          name: level.name,
          percent: formatPercent(level.percent),
        }),
        isActive: true,
      })),
    ],
    [levels],
  );
  /** The sort button of a column beside its filter. */
  const sortOf = (key: CustomerSortKey, column: string): FilterSort => ({
    column,
    state: stateOf(sort, key),
    onChange: () => onSortChange(nextSort(sort, key)),
  });
  const text = (key: CustomerFilterKey, sortKey: CustomerSortKey, column: string) => ({
    stacked,
    text: t(`customers.filter.${key}`),
    sort: sortOf(sortKey, column),
    value: filters[key],
    onChange: (event: ChangeEvent<HTMLInputElement>) => onFilterChange(key, event.target.value),
  });
  return {
    name: <FilterInput {...text("name", "name", t("customers.column.name"))} />,
    address: <FilterInput {...text("address", "address", t("customers.column.address"))} />,
    email: <FilterInput {...text("email", "email", t("customers.column.email"))} />,
    phone: <FilterInput {...text("phone", "phone", t("customers.column.phone"))} />,
    discountLevel: (
      <FilterSelect
        stacked={stacked}
        text={t("customers.filter.discountLevel")}
        sort={sortOf("discountLevel", t("customers.column.discountLevel"))}
        value={filters.discountLevel}
        onChange={(value) => onFilterChange("discountLevel", value)}
        options={levelOptions}
        allLabel={t("customers.filter.discountLevel.all")}
      />
    ),
    cardNumber: (
      <FilterInput {...text("cardNumber", "cardNumber", t("customers.column.cardNumber"))} />
    ),
  };
}

/** Whole percent as the list shows it ("10"); fractions keep their decimal comma ("7,5"). */
function formatPercent(percent: number | string): string {
  return String(Number(percent)).replace(".", ",");
}

/**
 * The filter row of the table header (desktop and tablet): one cell per column, the controls directly under their
 * column header; the "Aktionen" cell stays empty.
 */
export function CustomerFilterRow(props: FilterFieldsProps) {
  const controls = useFilterControls(props, false);
  return (
    <tr className={tableStyles.filterRow}>
      <td>{controls.name}</td>
      <td>{controls.address}</td>
      <td>{controls.email}</td>
      <td>{controls.phone}</td>
      <td>{controls.discountLevel}</td>
      <td>{controls.cardNumber}</td>
      <td />
    </tr>
  );
}

interface CustomerFiltersProps extends FilterFieldsProps {
  /** The number of filters that are set (shown on the button). */
  filterCount: number;
  /** Shown inside the disclosure after the fields (the reset button). */
  extra?: ReactNode;
}

/** Phones (card layout): the filters stacked behind a "Filter (n)" button. */
export function CustomerFilters({ filterCount, extra, ...props }: CustomerFiltersProps) {
  const ids = useId();
  const panelId = `${ids}-panel`;
  const [open, setOpen] = useState(false);
  const controls = useFilterControls(props, true);
  return (
    <div className={disclosureStyles.disclosure}>
      <button
        type="button"
        tabIndex={0}
        className={disclosureStyles.toggle}
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((current) => !current)}
      >
        {filterCount > 0
          ? t("customers.filter.toggle.count", { count: filterCount })
          : t("customers.filter.toggle")}
      </button>
      <div id={panelId} className={disclosureStyles.panel} hidden={!open}>
        {controls.name}
        {controls.address}
        {controls.email}
        {controls.phone}
        {controls.discountLevel}
        {controls.cardNumber}
        {extra}
      </div>
    </div>
  );
}
