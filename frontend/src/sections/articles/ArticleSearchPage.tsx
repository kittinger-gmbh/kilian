import {
  useEffect,
  useId,
  useRef,
  useState,
  type FormEvent,
  type InputHTMLAttributes,
} from "react";
import { useResourceApi } from "../../api/useResourceApi";
import { t, type MessageKey } from "../../i18n/de";
import listStyles from "../../components/ListPage.module.css";
import { useReferenceLists } from "./ArticleFilters";
import { SearchableSelect } from "../../components/SearchableSelect";
import { ArticleTable } from "./ArticleTable";
import { Pagination } from "./Pagination";
import {
  SEARCH_FIELD_ORDER,
  useArticleSearch,
  type SearchField,
  type SearchStatus,
  type SearchStock,
} from "./useArticleSearch";
import styles from "./ArticleSearchPage.module.css";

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

interface LocationOption {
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

/** "3 Artikel gefunden", "1 Artikel gefunden", "Kein Artikel gefunden.", with the page when there are several. */
function countText(match: number, page: number, pageCount: number): string {
  let text: string;
  if (match === 0) {
    text = t("articles.search.count.none");
  } else if (match === 1) {
    text = t("articles.search.count.one");
  } else {
    text = t("articles.search.count", { count: match });
  }
  return pageCount > 1 ? `${text} · ${t("articles.count.page", { page, pageCount })}` : text;
}

interface TextFieldProps extends InputHTMLAttributes<HTMLInputElement> {
  id: string;
  label: string;
  hint?: string;
  error?: MessageKey;
  wide?: boolean;
}

/** A text field with its label, an optional hint and an optional message, both referenced by the input. */
function TextField({ id, label, hint, error, wide, ...input }: TextFieldProps) {
  const hintId = hint ? `${id}-hint` : undefined;
  const errorId = error ? `${id}-error` : undefined;
  return (
    <div className={`${styles.field} ${wide ? styles.wide : ""}`}>
      <label htmlFor={id}>{label}</label>
      {hint && (
        <p id={hintId} className={styles.hint}>
          {hint}
        </p>
      )}
      <input
        id={id}
        type="text"
        autoComplete="off"
        aria-invalid={error ? true : undefined}
        aria-describedby={[hintId, errorId].filter(Boolean).join(" ") || undefined}
        {...input}
      />
      {error && (
        <p id={errorId} className={styles.error}>
          {t(error)}
        </p>
      )}
    </div>
  );
}

/** The advanced search (`/artikelverwaltung/suche`): a form on top, the result below it. */
export function ArticleSearchPage() {
  const search = useArticleSearch();
  const lists = useReferenceLists();
  const locations = useLocationOptions();
  const locationName = locations.find(
    (location) => location.id === search.criteria.stockLocationId,
  )?.name;
  const ids = useId();
  const headingId = useId();
  const resultId = useId();
  const resultRef = useRef<HTMLHeadingElement>(null);
  const countRef = useRef<HTMLParagraphElement>(null);
  // Set by "Suchen": the result heading takes focus once the answer is shown.
  const focusResult = useRef(false);
  // Set when the person changes the page: the count line takes focus once that page is shown.
  const focusCount = useRef(false);

  const { data, loading, error, ran, drafts, errors, submitCount } = search;
  useEffect(() => {
    if (focusResult.current && ran && !loading) {
      focusResult.current = false;
      resultRef.current?.focus();
    }
  }, [ran, loading, submitCount, data, error]);
  useEffect(() => {
    if (focusCount.current && !loading && data) {
      focusCount.current = false;
      countRef.current?.focus();
      countRef.current?.scrollIntoView?.({ block: "start" });
    }
  }, [data, loading]);

  const field = (name: string) => `${ids}-${name}`;
  const fieldError = (name: SearchField) => errors[name];

  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    focusResult.current = true;
    const found = search.submit();
    const first = SEARCH_FIELD_ORDER.find((name) => found[name] !== undefined);
    if (first) {
      focusResult.current = false;
      document.getElementById(field(first))?.focus();
    }
  };

  const changePage = (page: number) => {
    focusCount.current = true;
    search.setPage(page);
  };

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("articles.search.title")}</h1>
      <form className={styles.form} onSubmit={onSubmit} noValidate>
        <div className={styles.grid}>
          <TextField
            id={field("name")}
            label={t("articles.search.name")}
            hint={t("articles.search.name.hint")}
            error={fieldError("name")}
            value={drafts.name}
            onChange={(e) => search.changeDrafts({ name: e.target.value })}
            wide
          />
          <TextField
            id={field("manufacturerNumber")}
            label={t("articles.search.manufacturerNumber")}
            hint={t("articles.search.manufacturerNumber.hint")}
            error={fieldError("manufacturerNumber")}
            value={drafts.manufacturerNumber}
            onChange={(e) => search.changeDrafts({ manufacturerNumber: e.target.value })}
            wide
          />
          <div className={styles.field}>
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
          <div className={styles.field}>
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
          <TextField
            id={field("ean")}
            label={t("articles.search.ean")}
            hint={t("articles.search.ean.hint")}
            error={fieldError("ean")}
            inputMode="numeric"
            value={drafts.ean}
            onChange={(e) => search.changeDrafts({ ean: e.target.value })}
            wide
          />
          <div className={`${styles.field} ${styles.wide}`}>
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
          <div className={styles.field}>
            <label id={field("location-label")} htmlFor={field("location")}>
              {t("articles.search.location")}
            </label>
            <p id={field("location-hint")} className={styles.hint}>
              {t("articles.search.location.hint")}
            </p>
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
          </div>
          <div className={`${styles.field} ${styles.wide}`}>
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
        </div>
        <div className={styles.actions}>
          <button type="submit" className={styles.submit}>
            {t("articles.search.submit")}
          </button>
          <button type="button" className={styles.reset} onClick={search.reset}>
            {t("articles.search.reset")}
          </button>
        </div>
      </form>

      {ran && (
        <section className={styles.result} aria-labelledby={resultId}>
          <h2 id={resultId} ref={resultRef} tabIndex={-1} className={styles.resultHeading}>
            {t("articles.search.result")}
          </h2>
          {error ? (
            <div className={listStyles.error}>
              <p>
                {error.network
                  ? t("error.network.body")
                  : t("error.unexpected.body", {
                      traceId: error.traceId ?? "-",
                    })}
              </p>
              <button type="button" onClick={search.retry}>
                {t("error.retry")}
              </button>
            </div>
          ) : data === null ? (
            <p>{t("loading")}</p>
          ) : (
            <>
              <p ref={countRef} role="status" tabIndex={-1} className={styles.count}>
                {countText(data.matchCount, data.page, data.pageCount)}
              </p>
              {data.matchCount > 0 && (
                <>
                  <ArticleTable
                    articles={data.items}
                    mode="search"
                    busy={loading}
                    stockLocation={locationName}
                  />
                  <Pagination
                    page={data.page}
                    pageCount={data.pageCount}
                    onPageChange={changePage}
                  />
                </>
              )}
            </>
          )}
        </section>
      )}
    </section>
  );
}
