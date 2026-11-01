import { useEffect, useId, useState, type ReactNode } from "react";
import { SessionExpiredError } from "../../api/client";
import { useResourceApi } from "../../api/useResourceApi";
import { t } from "../../i18n/de";
import { stockOf, type ArticleCriteria } from "./articleQuery";
import type { Drafts } from "./useArticleList";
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

interface ArticleFiltersProps {
  drafts: Drafts;
  criteria: ArticleCriteria;
  vendors: readonly VendorOption[];
  categories: readonly CategoryOption[];
  onDraftChange: (field: keyof Drafts, value: string) => void;
  onApply: (change: Partial<Omit<ArticleCriteria, "page">>) => void;
  /** On phones the quick filters sit behind a "Filter (n)" button. */
  phone: boolean;
  /** The number of quick filters that are set (shown on the phone button). */
  filterCount: number;
  /** Phones: shown inside the disclosure after the fields (the reset button). */
  phoneExtra?: ReactNode;
}

const withInactiveMark = (name: string, isActive: boolean) =>
  isActive ? name : t("articles.form.option.inactive", { name });

/** The quick filters of the article list: Name, Lieferant, Kategorie, VK von, VK bis. */
export function ArticleFilters({
  drafts,
  criteria,
  vendors,
  categories,
  onDraftChange,
  onApply,
  phone,
  filterCount,
  phoneExtra,
}: ArticleFiltersProps) {
  const ids = useId();
  const panelId = `${ids}-panel`;
  const [open, setOpen] = useState(false);
  const field = (name: string) => `${ids}-${name}`;

  const fields = (
    <>
      <div className={styles.field}>
        <label htmlFor={field("name")}>{t("articles.filter.name")}</label>
        <input
          id={field("name")}
          type="text"
          autoComplete="off"
          value={drafts.name}
          onChange={(e) => onDraftChange("name", e.target.value)}
        />
      </div>
      <div className={styles.field}>
        <label htmlFor={field("vendor")}>{t("articles.filter.vendor")}</label>
        <select
          id={field("vendor")}
          value={criteria.vendorId ?? ""}
          onChange={(e) => onApply({ vendorId: e.target.value || undefined })}
        >
          <option value="">{t("articles.filter.vendor.all")}</option>
          {vendors.map((vendor) => (
            <option key={vendor.id} value={vendor.id}>
              {withInactiveMark(vendor.name, vendor.isActive)}
            </option>
          ))}
        </select>
      </div>
      <div className={styles.field}>
        <label htmlFor={field("category")}>{t("articles.filter.category")}</label>
        <select
          id={field("category")}
          value={criteria.categoryId ?? ""}
          onChange={(e) => onApply({ categoryId: e.target.value || undefined })}
        >
          <option value="">{t("articles.filter.category.all")}</option>
          {categories.map((category) => (
            <option key={category.id} value={category.id}>
              {withInactiveMark(category.displayName, category.isActive)}
            </option>
          ))}
        </select>
      </div>
      <div className={styles.field}>
        <label htmlFor={field("stock")}>{t("articles.filter.stock")}</label>
        <select
          id={field("stock")}
          value={criteria.stock ?? "all"}
          onChange={(e) =>
            onApply({ stock: e.target.value === "all" ? undefined : stockOf(e.target.value) })
          }
        >
          <option value="all">{t("articles.filter.stock.all")}</option>
          <option value="inStock">{t("articles.filter.stock.inStock")}</option>
          <option value="noStock">{t("articles.filter.stock.noStock")}</option>
        </select>
      </div>
      <div className={`${styles.field} ${styles.price}`}>
        <label htmlFor={field("from")}>{t("articles.filter.sellingPriceFrom")}</label>
        <input
          id={field("from")}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={drafts.sellingPriceFrom}
          onChange={(e) => onDraftChange("sellingPriceFrom", e.target.value)}
        />
      </div>
      <div className={`${styles.field} ${styles.price}`}>
        <label htmlFor={field("to")}>{t("articles.filter.sellingPriceTo")}</label>
        <input
          id={field("to")}
          type="text"
          inputMode="decimal"
          autoComplete="off"
          value={drafts.sellingPriceTo}
          onChange={(e) => onDraftChange("sellingPriceTo", e.target.value)}
        />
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
          ? t("articles.filter.toggle.count", { count: filterCount })
          : t("articles.filter.toggle")}
      </button>
      <div id={panelId} className={styles.panel} hidden={!open}>
        {fields}
        {phoneExtra}
      </div>
    </div>
  );
}
