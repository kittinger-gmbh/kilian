import { useEffect, useId, useRef } from "react";
import { t } from "../../i18n/de";
import listStyles from "../../components/ListPage.module.css";
import { ArticleTable, type ArticleTablePick } from "./ArticleTable";
import { Pagination } from "./Pagination";
import type { LocationOption } from "./ArticleSearchForm";
import type { ArticleSearch } from "./useArticleSearch";
import styles from "./ArticleSearchPage.module.css";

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

interface ArticleSearchResultsProps {
  search: ArticleSearch;
  /** The stock locations; the name of the searched location labels the stock column. */
  locations: readonly LocationOption[];
  /** The dialog's "Auswählen" per row; the page shows plain rows. */
  pick?: ArticleTablePick;
}

/**
 * The result of an advanced search (page and dialog): the heading "Ergebnis", the count, the table and the pages.
 * Nothing is shown before a search was submitted. Focus: the heading after "Suchen", the count after a page change.
 */
export function ArticleSearchResults({ search, locations, pick }: ArticleSearchResultsProps) {
  const { ran, data, loading, error, submitCount, criteria } = search;
  const locationName = locations.find((location) => location.id === criteria.stockLocationId)?.name;
  const resultId = useId();
  const resultRef = useRef<HTMLHeadingElement>(null);
  const countRef = useRef<HTMLParagraphElement>(null);
  // The submit already answered: the heading takes focus once its answer is shown. Starts at the
  // current count, so a result that is there on mount does not take the focus.
  const handledSubmit = useRef(submitCount);
  // Set when the person changes the page: the count line takes focus once that page is shown.
  const focusCount = useRef(false);

  useEffect(() => {
    if (submitCount !== handledSubmit.current && ran && !loading) {
      handledSubmit.current = submitCount;
      resultRef.current?.focus();
    }
  }, [ran, loading, submitCount]);
  useEffect(() => {
    if (focusCount.current && !loading && data) {
      focusCount.current = false;
      countRef.current?.focus();
      countRef.current?.scrollIntoView?.({ block: "start" });
    }
  }, [data, loading]);

  if (!ran) {
    return null;
  }

  const changePage = (page: number) => {
    focusCount.current = true;
    search.setPage(page);
  };

  return (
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
                pick={pick}
              />
              <Pagination page={data.page} pageCount={data.pageCount} onPageChange={changePage} />
            </>
          )}
        </>
      )}
    </section>
  );
}
