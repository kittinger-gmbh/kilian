import { useEffect, useRef, useState, type FormEvent, type InputHTMLAttributes } from "react";
import { useResourceApi } from "../../api/useResourceApi";
import { t, type MessageKey } from "../../i18n/de";
import { SearchableSelect } from "../../components/SearchableSelect";
import { CameraScanButton } from "../../components/camera/CameraScanButton";
import { useReferenceLists } from "./ArticleFilters";
import {
  SEARCH_FIELD_ORDER,
  type ArticleSearch,
  type SearchField,
  type SearchStatus,
  type SearchStock,
} from "./useArticleSearch";
import styles from "./ArticleSearchPage.module.css";
import compactStyles from "./ArticleSearchCompact.module.css";

const STATUSES: [SearchStatus, MessageKey][] = [
  ["all", "articles.search.status.all"],
  ["active", "common.status.active"],
  ["inactive", "common.status.inactive"],
];

const STOCKS: [SearchStock, MessageKey][] = [
  ["all", "articles.filter.stock.all"],
  ["inStock", "articles.filter.stock.inStock"],
  ["noStock", "articles.filter.stock.noStock"],
];

export interface LocationOption {
  id: string;
  name: string;
  isActive: boolean;
}

/** The stock locations of the search's location select, all of them (deactivated ones are marked). */
function useLocationOptions(): LocationOption[] {
  const { api } = useResourceApi("/api/articles");
  const [locations, setLocations] = useState<LocationOption[]>([]);
  useEffect(() => {
    const controller = new AbortController();
    api.getJson<LocationOption[]>("/api/stock-locations", { signal: controller.signal }).then(
      (list) => {
        if (!controller.signal.aborted) setLocations(list);
      },
      () => {
        // Without the list the select offers "Alle Lagerorte" only; the results report their own failures.
      },
    );
    return () => controller.abort();
  }, [api]);
  return locations;
}

/** The reference data of the search form: vendors, categories and stock locations. */
export function useSearchReferences() {
  const lists = useReferenceLists();
  const locations = useLocationOptions();
  return { lists, locations };
}

export type SearchReferences = ReturnType<typeof useSearchReferences>;

interface TextFieldProps extends InputHTMLAttributes<HTMLInputElement> {
  id: string;
  label: string;
  hint?: string;
  error?: MessageKey;
  /** The compact layout (the checkout dialog): the field spans two of four columns. */
  wide?: boolean;
  /** The grid placement of the field in the regular layout. */
  className?: string;
  /** Given: a camera button right of the input; a code is delivered like typed digits. */
  onCode?: (digits: string) => void;
}

/**
 * A text field with its label, an optional hint and an optional message, both referenced by the input. The hint sits
 * below the input, so the labels and inputs of a row line up whatever the length of the hints.
 */
function TextField({ id, label, hint, error, wide, className, onCode, ...input }: TextFieldProps) {
  const hintId = hint ? `${id}-hint` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  const inputRef = useRef<HTMLInputElement>(null);
  const control = (
    <input
      ref={inputRef}
      id={id}
      type="text"
      autoComplete="off"
      aria-invalid={error ? true : undefined}
      aria-describedby={[hintId, errorId].filter(Boolean).join(" ") || undefined}
      {...input}
    />
  );
  const hintNode = hint && (
    <p id={hintId} className={styles.hint}>
      {hint}
    </p>
  );
  return (
    <div
      className={[styles.field, wide ? compactStyles.span : "", className]
        .filter(Boolean)
        .join(" ")}
    >
      <label htmlFor={id}>{label}</label>
      {onCode ? (
        <div className={styles.inputRow}>
          {control}
          <CameraScanButton mode="once" onCode={onCode} onClose={() => inputRef.current?.focus()} />
        </div>
      ) : (
        control
      )}
      {hintNode}
      {error && (
        <p id={errorId} className={styles.error}>
          {t(error)}
        </p>
      )}
    </div>
  );
}

interface ArticleSearchFormProps {
  search: ArticleSearch;
  references: SearchReferences;
  /** Prefix of the field ids; unique per page or dialog. */
  idPrefix: string;
  /**
   * The checkout dialog: no purchase price filters (EK), no status, stock or location filters, the price range side
   * by side and four columns.
   */
  compact?: boolean;
}

/**
 * The criteria of the advanced search (page and dialog): the fields, "Suchen" and "Zurücksetzen". Drafts are
 * checked on submit; the first invalid field takes the focus.
 */
export function ArticleSearchForm({
  search,
  references,
  idPrefix,
  compact = false,
}: ArticleSearchFormProps) {
  const { lists, locations } = references;
  const { drafts, errors } = search;
  const field = (name: string) => `${idPrefix}-${name}`;
  const fieldError = (name: SearchField) => errors[name];
  // Compact: the wide fields and the two pickers span two of four columns.
  const spanClass = compact ? compactStyles.span : "";
  // Regular: the grid places the first four fields in two columns (see ArticleSearchPage.module.css); the rest flows.
  const place = (name: string) => (compact ? undefined : styles[name]);

  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const found = search.submit();
    const first = SEARCH_FIELD_ORDER.find((name) => found[name] !== undefined);
    if (first) {
      document.getElementById(field(first))?.focus();
    }
  };

  const nameField = (
    <TextField
      id={field("name")}
      label={t("articles.search.name")}
      hint={t("articles.search.name.hint")}
      error={fieldError("name")}
      value={drafts.name}
      onChange={(e) => search.changeDrafts({ name: e.target.value })}
      wide={compact}
      className={place("placeName")}
    />
  );

  const manufacturerNumberField = (
    <TextField
      id={field("manufacturerNumber")}
      label={t("articles.search.manufacturerNumber")}
      hint={t("articles.search.manufacturerNumber.hint")}
      error={fieldError("manufacturerNumber")}
      value={drafts.manufacturerNumber}
      onChange={(e) => search.changeDrafts({ manufacturerNumber: e.target.value })}
      className={place("placeManufacturer")}
    />
  );

  const vendorField = (
    <div className={[styles.field, spanClass, place("placeVendor")].filter(Boolean).join(" ")}>
      <label id={field("vendor-label")} htmlFor={field("vendor")}>
        {t("articles.filter.vendor")}
      </label>
      <SearchableSelect
        id={field("vendor")}
        label={t("articles.filter.vendor")}
        labelledBy={field("vendor-label")}
        value={drafts.vendorId}
        onChange={(value) => search.changeDrafts({ vendorId: value })}
        options={lists.vendors.map((v) => ({
          value: v.id,
          label: v.name,
          isActive: v.isActive,
        }))}
        allLabel={t("articles.filter.vendor.all")}
      />
    </div>
  );

  const categoryField = (
    <div className={[styles.field, spanClass].filter(Boolean).join(" ")}>
      <label id={field("category-label")} htmlFor={field("category")}>
        {t("articles.filter.category")}
      </label>
      <SearchableSelect
        id={field("category")}
        label={t("articles.filter.category")}
        labelledBy={field("category-label")}
        value={drafts.categoryId}
        onChange={(value) => search.changeDrafts({ categoryId: value })}
        options={lists.categories.map((c) => ({
          value: c.id,
          label: c.displayName,
          isActive: c.isActive,
        }))}
        allLabel={t("articles.filter.category.all")}
      />
    </div>
  );

  // The price range side by side: one grid cell of the regular grid, a pair of the compact four-column grid.
  const sellingFields = (
    <div className={compact ? compactStyles.pair : styles.pair}>
      <TextField
        id={field("sellingPriceFrom")}
        label={t("articles.filter.sellingPriceFrom")}
        error={fieldError("sellingPriceFrom")}
        inputMode="decimal"
        value={drafts.sellingPriceFrom}
        onChange={(e) => search.changeDrafts({ sellingPriceFrom: e.target.value })}
      />
      <TextField
        id={field("sellingPriceTo")}
        label={t("articles.filter.sellingPriceTo")}
        inputMode="decimal"
        value={drafts.sellingPriceTo}
        onChange={(e) => search.changeDrafts({ sellingPriceTo: e.target.value })}
      />
    </div>
  );
  // The purchase price filters are not part of the compact layout (the checkout dialog).
  const buyingFields = compact ? null : (
    <div className={styles.pair}>
      <TextField
        id={field("buyingPriceFrom")}
        label={t("articles.search.buyingPriceFrom")}
        error={fieldError("buyingPriceFrom")}
        inputMode="decimal"
        value={drafts.buyingPriceFrom}
        onChange={(e) => search.changeDrafts({ buyingPriceFrom: e.target.value })}
      />
      <TextField
        id={field("buyingPriceTo")}
        label={t("articles.search.buyingPriceTo")}
        inputMode="decimal"
        value={drafts.buyingPriceTo}
        onChange={(e) => search.changeDrafts({ buyingPriceTo: e.target.value })}
      />
    </div>
  );

  const eanField = (
    <TextField
      id={field("ean")}
      label={t("articles.search.ean")}
      hint={t("articles.search.ean.hint")}
      error={fieldError("ean")}
      inputMode="numeric"
      value={drafts.ean}
      onChange={(e) => search.changeDrafts({ ean: e.target.value })}
      onCode={(digits) => search.changeDrafts({ ean: digits })}
      wide={compact}
      className={place("placeEan")}
    />
  );

  const stockField = (
    <div className={styles.field}>
      <span id={field("stock")} className={styles.label}>
        {t("articles.search.stock")}
      </span>
      <div role="radiogroup" aria-labelledby={field("stock")} className={styles.radios}>
        {STOCKS.map(([value, label]) => (
          <label key={value} className={styles.radio}>
            <input
              type="radio"
              name={field("stock")}
              value={value}
              checked={drafts.stock === value}
              onChange={() => search.changeDrafts({ stock: value })}
            />
            {t(label)}
          </label>
        ))}
      </div>
    </div>
  );

  const locationField = (
    <div className={styles.field}>
      <label id={field("location-label")} htmlFor={field("location")}>
        {t("articles.search.location")}
      </label>
      <SearchableSelect
        id={field("location")}
        label={t("articles.search.location")}
        labelledBy={field("location-label")}
        describedBy={field("location-hint")}
        value={drafts.stockLocationId}
        onChange={(value) => search.changeDrafts({ stockLocationId: value })}
        options={locations.map((l) => ({ value: l.id, label: l.name, isActive: l.isActive }))}
        allLabel={t("articles.search.location.all")}
      />
      <p id={field("location-hint")} className={styles.hint}>
        {t("articles.search.location.hint")}
      </p>
    </div>
  );

  const statusField = (
    <div className={styles.field}>
      <span id={field("status")} className={styles.label}>
        {t("common.status")}
      </span>
      <div role="radiogroup" aria-labelledby={field("status")} className={styles.radios}>
        {STATUSES.map(([value, label]) => (
          <label key={value} className={styles.radio}>
            <input
              type="radio"
              name={field("status")}
              value={value}
              checked={drafts.status === value}
              onChange={() => search.changeDrafts({ status: value })}
            />
            {t(label)}
          </label>
        ))}
      </div>
    </div>
  );

  // Compact: name and EAN side by side in the top row; then vendor and category; then the vendor article number
  // beside the price range. Four columns, no gaps.
  // Regular: two columns. Name over EAN and vendor over vendor article number (placed by the grid), then category
  // beside the selling price range, the purchase price range beside the status, and stock location beside stock.
  const grid = compact ? (
    <>
      {nameField}
      {eanField}
      {vendorField}
      {categoryField}
      {manufacturerNumberField}
      {sellingFields}
    </>
  ) : (
    <>
      {nameField}
      {eanField}
      {vendorField}
      {manufacturerNumberField}
      {categoryField}
      {sellingFields}
      {buyingFields}
      {statusField}
      {locationField}
      {stockField}
    </>
  );

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      <div className={compact ? compactStyles.grid : styles.grid}>{grid}</div>
      <div className={styles.actions}>
        <button type="submit" tabIndex={0} className={styles.submit}>
          {t("articles.search.submit")}
        </button>
        <button type="button" tabIndex={0} className={styles.reset} onClick={search.reset}>
          {t("articles.search.reset")}
        </button>
      </div>
    </form>
  );
}
