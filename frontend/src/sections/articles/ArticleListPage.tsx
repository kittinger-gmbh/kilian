import { PackageIcon } from "../../components/Icons";
import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { readAnyPrintDialog } from "../labels/printDialogRestore";
import { useResourceApi } from "../../api/useResourceApi";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { ListToolbar } from "../../components/ListToolbar";
import listStyles from "../../components/ListPage.module.css";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import tableStyles from "../../components/ListTable.module.css";
import { useSortAnnouncement } from "../../components/useSortAnnouncement";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { useIsPhone } from "../../shell/useIsPhone";
import { LabelPrintDialog } from "../labels/LabelPrintDialog";
import { labelSentToText } from "../labels/labelTexts";
import { ArticleActionButtons } from "./ArticleActionButtons";
import { formatQuantity } from "../stock/formatQuantity";
import { handedOver } from "./handedOver";
import {
  ArticleFilterRow,
  ArticleFilters,
  ArticleToolbarFilters,
  useReferenceLists,
} from "./ArticleFilters";
import { ArticleTable } from "./ArticleTable";
import type { ArticleSortKey } from "./articleQuery";
import {
  articleConfirmTexts,
  articleDoneText,
  closedArticleTexts,
  type ArticleConfirmKind,
} from "./articleConfirmTexts";
import { Pagination } from "./Pagination";
import { useArticleList } from "./useArticleList";
import type { Article } from "./types";
import styles from "./ArticleListPage.module.css";
import { ViewState } from "../../components/ViewState";

const NEW_ARTICLE = "/artikelverwaltung/artikel/neu";

/** "38 von 120 Artikeln", "120 Artikel", "1 Artikel", with "Seite x von y" when there are several pages. */
function countText(match: number, total: number, page: number, pageCount: number): string {
  let text: string;
  if (match !== total) {
    text = t("articles.count.some", { match, total });
  } else {
    text = total === 1 ? t("articles.count.one") : t("articles.count.all", { total });
  }
  return pageCount > 1 ? `${text} · ${t("articles.count.page", { page, pageCount })}` : text;
}

/** The article list (`/artikelverwaltung/artikel`): search, quick filters, a server-paged table. */
export function ArticleListPage() {
  const list = useArticleList();
  const lists = useReferenceLists();
  const { hasPermission } = useSession();
  const phone = useIsPhone();
  const headingId = useId();
  const countRef = useRef<HTMLParagraphElement>(null);
  // Set when the person changes the page; the count line takes focus once that page is shown.
  const focusCount = useRef(false);
  const { setActive, remove } = useResourceApi("/api/articles");
  const location = useLocation();
  const navigate = useNavigate();
  const [message, setMessage] = useState<StatusMessage | null>(() => handedOver(location.state));
  const dismissMessage = useCallback(() => setMessage(null), []);
  const [pending, setPending] = useState<{ kind: ArticleConfirmKind; article: Article } | null>(
    null,
  );

  // The handed-over message is shown once: the address is replaced without it.
  useEffect(() => {
    if (handedOver(location.state)) {
      void navigate(`${location.pathname}${location.search}`, { replace: true, state: null });
    }
  }, [location, navigate]);

  const { data, loading, error, criteria } = list;
  const sortColumn = useCallback((key: ArticleSortKey) => t(`articles.column.${key}`), []);
  const sortMessage = useSortAnnouncement(criteria.sort, sortColumn, loading);
  useEffect(() => {
    if (focusCount.current && !loading && data) {
      focusCount.current = false;
      countRef.current?.focus();
      countRef.current?.scrollIntoView?.({ block: "start" });
    }
  }, [data, loading]);

  const canEdit = hasPermission("articles.edit");
  const canDelete = hasPermission("articles.delete");
  const canPrint = hasPermission("labels.print");
  // The quantity dialog left for the printer page is opened again on return (printDialogRestore.ts).
  const [restoredPrintId] = useState(() => readAnyPrintDialog("article")?.target ?? null);
  const [printingId, setPrintingId] = useState<string | null>(restoredPrintId);

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) return false;
    const { kind, article } = pending;
    const result =
      kind === "delete"
        ? await remove(article.id, article.etag)
        : await setActive(article.id, kind === "reactivate", article.etag);
    if (
      result.kind !== "saved" &&
      result.kind !== "conflict" &&
      result.kind !== "gone" &&
      result.kind !== "hasStock" &&
      result.kind !== "hasStockMovements" &&
      result.kind !== "hasInventoryEntries"
    ) {
      return true;
    }
    setPending(null);
    if (result.kind === "saved") {
      setMessage({ tone: "success", text: articleDoneText(kind, article.name) });
    } else if (result.kind === "hasStock") {
      setMessage({
        tone: "error",
        text: t("articles.hasStock", {
          name: article.name,
          count: formatQuantity(result.stockTotal ?? 0),
        }),
      });
    } else if (result.kind === "hasStockMovements") {
      setMessage({
        tone: "error",
        text: t(
          result.count === 1 ? "articles.hasStockMovements.one" : "articles.hasStockMovements",
          { name: article.name, count: result.count },
        ),
      });
    } else if (result.kind === "hasInventoryEntries") {
      setMessage({
        tone: "error",
        text: t(
          result.count === 1 ? "articles.hasInventoryEntries.one" : "articles.hasInventoryEntries",
          { name: article.name, count: result.count },
        ),
      });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("articles.conflict") });
    } else {
      setMessage({ tone: "error", text: t("articles.gone") });
    }
    // The list is read again: the row is gone when it was deleted or deactivated.
    list.retry();
    return false;
  };
  const ready = lists.settled && data !== null;
  const noArticles = ready && data.totalCount === 0;
  const noMatches = ready && !noArticles && data.matchCount === 0;
  // Without matches among the active articles the person is told whether deactivated ones match.
  const onlyInactive = noMatches && !criteria.inactive && list.onlyInactiveMatch === true;
  const noMatchesText = noMatches && (criteria.inactive || list.onlyInactiveMatch === false);

  const resetButton = (
    <button type="button" tabIndex={0} className={styles.reset} onClick={list.reset}>
      {t("articles.filter.reset")}
    </button>
  );
  // The reset button has one place, the toolbar (on phones the end of the filter disclosure), whatever the list shows.
  const showReset = list.hasCriteria;

  const changePage = (page: number) => {
    focusCount.current = true;
    list.setPage(page);
  };

  return (
    <section className={listStyles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("articles.list.title")}</h1>
      <ListToolbar
        searchLabel={t("articles.list.search.label")}
        searchPlaceholder={t("articles.list.search.placeholder")}
        search={list.drafts.q}
        onSearchChange={(value) => list.setDraft("q", value)}
        // A camera code is typed into the search, like the digits themselves.
        onCode={(digits) => list.setDraft("q", digits)}
        showInactive={criteria.inactive === true}
        onShowInactiveChange={(value) => list.apply({ inactive: value || undefined })}
        addLabel={canEdit ? t("articles.add") : undefined}
        addHref={NEW_ARTICLE}
        filters={
          phone ? (
            <ArticleFilters
              drafts={list.drafts}
              criteria={criteria}
              vendors={lists.vendors}
              categories={lists.categories}
              onDraftChange={list.setDraft}
              onPriceClose={list.normalizePrice}
              onApply={list.apply}
              filterCount={list.filterCount}
              extra={showReset ? resetButton : undefined}
            />
          ) : error ? (
            // Without the table there is no filter row: the quick filters stay in the toolbar.
            <ArticleToolbarFilters
              drafts={list.drafts}
              criteria={criteria}
              vendors={lists.vendors}
              categories={lists.categories}
              onDraftChange={list.setDraft}
              onPriceClose={list.normalizePrice}
              onApply={list.apply}
            />
          ) : undefined
        }
        extraButtons={!phone && showReset ? resetButton : undefined}
      />
      {error ? (
        <ViewState
          kind="error"
          text={
            error.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: error.traceId ?? "-" })
          }
          onRetry={list.retry}
        />
      ) : !ready ? (
        <ViewState kind="loading" />
      ) : noArticles ? (
        <ViewState
          kind="empty"
          icon={PackageIcon}
          text={t("articles.empty")}
          action={
            canEdit ? (
              <Link to={NEW_ARTICLE} className={styles.link}>
                {t("articles.empty.add")}
              </Link>
            ) : undefined
          }
        />
      ) : (
        <>
          <p role="status" className={tableStyles.visuallyHidden}>
            {sortMessage}
          </p>
          <p ref={countRef} role="status" tabIndex={-1} className={styles.count}>
            {countText(data.matchCount, data.totalCount, data.page, data.pageCount)}
          </p>
          <ArticleTable
            articles={data.items}
            mode="list"
            withDelete={canDelete}
            withPrint={canPrint}
            busy={loading}
            sort={criteria.sort}
            filterRow={
              phone ? undefined : (
                <ArticleFilterRow
                  drafts={list.drafts}
                  criteria={criteria}
                  vendors={lists.vendors}
                  categories={lists.categories}
                  onDraftChange={list.setDraft}
                  onPriceClose={list.normalizePrice}
                  onApply={list.apply}
                />
              )
            }
            renderActions={
              canEdit || canPrint
                ? (article) => (
                    <ArticleActionButtons
                      article={article}
                      canDelete={canDelete}
                      canEdit={canEdit}
                      // The list rows do not carry the EAN: the dialog reads the article and says when it has none.
                      print={
                        canPrint
                          ? { hasMainEan: true, onPrint: () => setPrintingId(article.id) }
                          : undefined
                      }
                      onAction={(kind) => setPending({ kind, article })}
                    />
                  )
                : undefined
            }
          />
          {onlyInactive ? (
            <div className={styles.state}>
              <p>{t("articles.onlyInactive")}</p>
              <button
                type="button"
                tabIndex={0}
                className={styles.reset}
                onClick={() => list.apply({ inactive: true })}
              >
                {t("common.showInactive")}
              </button>
            </div>
          ) : noMatchesText ? (
            <p>{t("articles.noMatches")}</p>
          ) : noMatches ? (
            <p>{t("loading")}</p>
          ) : (
            <Pagination page={data.page} pageCount={data.pageCount} onPageChange={changePage} />
          )}
        </>
      )}
      <ConfirmDialog
        open={pending !== null}
        {...(pending
          ? articleConfirmTexts(pending.kind, pending.article.name)
          : closedArticleTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      {printingId !== null && (
        <LabelPrintDialog
          articleId={printingId}
          prefill={1}
          restoring={printingId === restoredPrintId}
          onClose={() => setPrintingId(null)}
          onPrinted={({ labelCount, articleName, printerName }) => {
            setPrintingId(null);
            setMessage({
              tone: "success",
              text: labelSentToText(labelCount, articleName, printerName),
            });
          }}
        />
      )}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
