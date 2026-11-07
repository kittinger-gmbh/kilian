import { useEffect, useId, useMemo, useState, type ReactNode } from "react";
import { SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import { FilterInput, FilterSelect } from "../../components/FilterControls";
import { t } from "../../i18n/de";
import { stockOf, type ArticleCriteria } from "./articleQuery";
import type { Drafts } from "./useArticleList";
import tableStyles from "../../components/ListTable.module.css";
import styles from "./ArticleFilters.module.css";

export interface VendorOption {
  id: string;
  name: string;
  isActive: boolean;
}

export interface CategoryOption {
  id: string;
  displayName: string;
  isActive: boolean;
}

export interface ReferenceLists {
  /** False until the vendors and categories have been read (or reading them failed). */
  settled: boolean;
  vendors: VendorOption[];
  categories: CategoryOption[];
}

const NOT_SETTLED: ReferenceLists = { settled: false, vendors: [], categories: [] };

/**
 * All vendors and categories, deactivated ones included (an article may still belong to one), read
 * once. If they cannot be read the selects stay empty; the list itself reports its own failures.
 */
export function useReferenceLists(): ReferenceLists {
  const { api } = useResourceApi("/api/articles");
  const [lists, setLists] = useState<ReferenceLists>(NOT_SETTLED);

  useEffect(() => {
    const controller = new AbortController();
    const options = { signal: controller.signal };
    Promise.all([
      api.getJson<VendorOption[]>("/api/vendors", options),
      api.getJson<CategoryOption[]>("/api/categories", options),
    ]).then(
      ([vendors, categories]) => {
        if (!controller.signal.aborted) {
          setLists({
            settled: true,
            vendors,
            categories: [...categories].sort((a, b) =>
              a.displayName.localeCompare(b.displayName, "de"),
            ),
          });
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted && !(error instanceof SessionExpiredError)) {
          setLists({ settled: true, vendors: [], categories: [] });
        }
      },
    );
    return () => controller.abort();
  }, [api]);

  return lists;
}

interface FilterFieldsProps {
  drafts: Drafts;
  criteria: ArticleCriteria;
  vendors: readonly VendorOption[];
  categories: readonly CategoryOption[];
  onDraftChange: (field: keyof Drafts, value: string) => void;
  onApply: (change: Partial<Omit<ArticleCriteria, "page">>) => void;
}

/** The controls of the quick filters, one element per filter (named, not yet laid out). */
function useFilterControls(
  { drafts, criteria, vendors, categories, onDraftChange, onApply }: FilterFieldsProps,
  stacked: boolean,
) {
  const vendorOptions = useMemo(
    () => vendors.map((v) => ({ value: v.id, label: v.name, isActive: v.isActive })),
    [vendors],
  );
  const categoryOptions = useMemo(
    () => categories.map((c) => ({ value: c.id, label: c.displayName, isActive: c.isActive })),
    [categories],
  );
  const stockOptions = useMemo(
    () => [
      { value: "inStock", label: t("articles.filter.stock.inStock") },
      { value: "noStock", label: t("articles.filter.stock.noStock") },
      { value: "negative", label: t("articles.filter.stock.negative") },
    ],
    [],
  );
  return {
    name: (
      <FilterInput
        stacked={stacked}
        text={t("articles.filter.name")}
        value={drafts.name}
        onChange={(e) => onDraftChange("name", e.target.value)}
      />
    ),
    vendor: (
      <FilterSelect
        stacked={stacked}
        text={t("articles.filter.vendor")}
        value={criteria.vendorId ?? ""}
        onChange={(value) => onApply({ vendorId: value || undefined })}
        options={vendorOptions}
        allLabel={t("articles.filter.vendor.all")}
      />
    ),
    category: (
      <FilterSelect
        stacked={stacked}
        text={t("articles.filter.category")}
        value={criteria.categoryId ?? ""}
        onChange={(value) => onApply({ categoryId: value || undefined })}
        options={categoryOptions}
        allLabel={t("articles.filter.category.all")}
      />
    ),
    stock: (
      <FilterSelect
        stacked={stacked}
        text={t("articles.filter.stock")}
        value={criteria.stock ?? "all"}
        onChange={(value) => onApply({ stock: value === "all" ? undefined : stockOf(value) })}
        options={stockOptions}
        allLabel={t("articles.filter.stock.all")}
        allValue="all"
      />
    ),
    priceFrom: (
      <FilterInput
        stacked={stacked}
        text={t("articles.filter.sellingPriceFrom")}
        placeholder={stacked ? undefined : t("articles.filter.sellingPriceFrom")}
        inputMode="decimal"
        value={drafts.sellingPriceFrom}
        onChange={(e) => onDraftChange("sellingPriceFrom", e.target.value)}
      />
    ),
    priceTo: (
      <FilterInput
        stacked={stacked}
        text={t("articles.filter.sellingPriceTo")}
        placeholder={stacked ? undefined : t("articles.filter.sellingPriceTo")}
        inputMode="decimal"
        value={drafts.sellingPriceTo}
        onChange={(e) => onDraftChange("sellingPriceTo", e.target.value)}
      />
    ),
  };
}

/**
 * The filter row of the article table's header (desktop and tablet): one cell per column of the list,
 * the controls directly under their column header. Name, Lieferant, Kategorie, VK (von and bis), Bestand;
 * the "Aktionen" cell stays empty. The "von" and "bis" inputs are stacked.
 */
export function ArticleFilterRow(props: FilterFieldsProps) {
  const controls = useFilterControls(props, false);
  return (
    <tr className={tableStyles.filterRow}>
      <td>{controls.name}</td>
      <td>{controls.vendor}</td>
      <td>{controls.category}</td>
      <td>
        <div className={styles.pair}>
          {controls.priceFrom}
          {controls.priceTo}
        </div>
      </td>
      <td>{controls.stock}</td>
      <td />
    </tr>
  );
}

/**
 * The quick filters as a row of the toolbar (desktop), for when the table header that carries them is not shown: the
 * error state, where the person changes or resets the criteria that caused it.
 */
export function ArticleToolbarFilters(props: FilterFieldsProps) {
  const controls = useFilterControls(props, false);
  return (
    <div className={styles.toolbarFilters}>
      {controls.name}
      {controls.vendor}
      {controls.category}
      {controls.priceFrom}
      {controls.priceTo}
      {controls.stock}
    </div>
  );
}

interface ArticleFiltersProps extends FilterFieldsProps {
  /** The number of quick filters that are set (shown on the button). */
  filterCount: number;
  /** Shown inside the disclosure after the fields (the reset button). */
  extra?: ReactNode;
}

/** Phones (card layout): the quick filters stacked behind a "Filter (n)" button. */
export function ArticleFilters({ filterCount, extra, ...props }: ArticleFiltersProps) {
  const ids = useId();
  const panelId = `${ids}-panel`;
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
          ? t("articles.filter.toggle.count", { count: filterCount })
          : t("articles.filter.toggle")}
      </button>
      <div id={panelId} className={styles.panel} hidden={!open}>
        {controls.name}
        {controls.vendor}
        {controls.category}
        {controls.stock}
        {controls.priceFrom}
        {controls.priceTo}
        {extra}
      </div>
    </div>
  );
}
