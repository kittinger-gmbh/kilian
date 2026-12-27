import type { ReactNode } from "react";
import { Link } from "react-router";
import { t } from "../../i18n/de";
import tableStyles from "../../components/ListTable.module.css";
import { formatQuantity } from "../../lib/formatQuantity";
import { formatOptionalEuro } from "../../lib/formatEuro";
import { formatSellingPrice } from "../../lib/formatSellingPrice";
import { ariaSortOf as ariaSort, type SortState } from "../../components/sortState";
import type { ArticleSortKey } from "./articleQuery";
import type { Article } from "./types";
import styles from "./ArticleTable.module.css";
import { Badge } from "../../components/Badge";
import { PlusIcon } from "../../components/Icons";

interface ArticleTableProps {
  articles: readonly Article[];
  /** `list`: the article list with row actions; `search`: the advanced search result. */
  mode: "list" | "search";
  /** List mode: the content of the "Aktionen" cell of a row. */
  renderActions?: (article: Article) => ReactNode;
  /** List mode: the "Aktionen" column is 11 rem with the delete action and 7.5 rem without. */
  withDelete?: boolean;
  /** The rows also carry the print action (`labels.print`): one more icon button in the actions column. */
  withPrint?: boolean;
  /** The next page is on its way. */
  busy?: boolean;
  /** List mode: the filter row (a `<tr>` with one cell per column) under the column headers. */
  filterRow?: ReactNode;
  /** List mode: the sorted column; its header carries `aria-sort` (feature 008). */
  sort?: SortState<ArticleSortKey>;
  /** Search with a location: its name for the column "Bestand {Lagerort}" (the figure is `stockAtLocation`). */
  stockLocation?: string;
  /**
   * Search mode in a dialog: a button per row (`label`) picks the article; Enter on a focused row picks it too.
   */
  pick?: ArticleTablePick;
  /**
   * Search mode in the checkout dialog: no purchase price and no status column; a deactivated row
   * carries the badge "Deaktiviert" in its name cell.
   */
  compact?: boolean;
}

export interface ArticleTablePick {
  label: string;
  onPick: (article: Article) => void;
  /** Point of sale: deactivated rows keep their status but cannot be picked (no enabled button, no Enter). */
  activeOnly?: boolean;
}

/** A vendor or category name; a deactivated one is followed by the muted text "(deaktiviert)". */
function Reference({ name, isActive }: { name: string; isActive: boolean }) {
  return (
    <>
      {name}
      {!isActive && (
        <>
          {" "}
          <span className={styles.muted}>{t("articles.details.inactiveReference")}</span>
        </>
      )}
    </>
  );
}

/**
 * One semantic table; below 768 px the same markup is laid out as cards (data-labels). The name is a
 * link to the details page.
 */
export function ArticleTable({
  articles,
  mode,
  renderActions,
  withDelete = false,
  withPrint = false,
  busy = false,
  filterRow,
  sort,
  stockLocation,
  pick,
  compact = false,
}: ArticleTableProps) {
  const list = mode === "list";
  // Edit and deactivate, plus delete (Admins) and print: the column is sized for the buttons it holds.
  const buttonCount = 2 + (withDelete ? 1 : 0) + (withPrint ? 1 : 0);
  const actionsClass = [styles.actionsNarrow, styles.actionsWide, styles.actionsWidest][
    buttonCount - 2
  ];
  return (
    <table
      className={`${tableStyles.table} ${stockLocation !== undefined ? styles.withLocation : ""}`}
      aria-busy={busy || undefined}
    >
      <caption className={tableStyles.visuallyHidden}>
        {list ? t("articles.list.title") : t("articles.search.caption")}
      </caption>
      <thead>
        <tr>
          <th scope="col" aria-sort={ariaSort(sort, "name")}>
            {t("articles.column.name")}
          </th>
          <th scope="col" className={styles.vendor} aria-sort={ariaSort(sort, "vendor")}>
            {t("articles.column.vendor")}
          </th>
          <th scope="col" className={styles.category} aria-sort={ariaSort(sort, "category")}>
            {t("articles.column.category")}
          </th>
          {!list && !compact && (
            <th scope="col" className={`${tableStyles.numeric} ${styles.compact}`}>
              {t("articles.column.buyingPrice")}
            </th>
          )}
          <th
            scope="col"
            className={`${tableStyles.numeric} ${list ? styles.price : styles.compact}`}
            aria-sort={ariaSort(sort, "sellingPrice")}
          >
            {t("articles.column.sellingPrice")}
          </th>
          <th
            scope="col"
            className={`${tableStyles.numeric} ${list ? styles.stock : styles.compact}`}
            aria-sort={ariaSort(sort, "stock")}
          >
            {t("articles.column.stock")}
          </th>
          {!list && stockLocation !== undefined && (
            <th scope="col" className={`${tableStyles.numeric} ${styles.compact}`}>
              {t("articles.column.stockAt", { location: stockLocation })}
            </th>
          )}
          {list ? (
            <th scope="col" className={actionsClass}>
              {t("common.column.actions")}
            </th>
          ) : (
            !compact && (
              <th scope="col" className={styles.status}>
                {t("articles.column.status")}
              </th>
            )
          )}
          {!list && pick && (
            <th scope="col" className={styles.compact}>
              {t("common.column.actions")}
            </th>
          )}
        </tr>
        {list && filterRow}
      </thead>
      <tbody>
        {articles.map((article) => (
          <tr
            key={article.id}
            tabIndex={pick ? 0 : undefined}
            onKeyDown={
              pick
                ? (event) => {
                    // Only the row itself: Enter on its button is the button's click.
                    if (
                      event.key === "Enter" &&
                      event.target === event.currentTarget &&
                      (!pick.activeOnly || article.isActive)
                    ) {
                      pick.onPick(article);
                    }
                  }
                : undefined
            }
          >
            <td className={tableStyles.name}>
              <span className={tableStyles.nameText}>
                <Link className={tableStyles.nameLink} to={`/artikel/${article.id}`}>
                  {article.name}
                </Link>
              </span>
              {(list || compact) && !article.isActive && (
                <Badge>{t("common.status.inactive")}</Badge>
              )}
            </td>
            <td className={tableStyles.labelled} data-label={t("articles.column.vendor")}>
              <Reference name={article.vendor.name} isActive={article.vendor.isActive} />
              {article.manufacturerNumber && (
                <span className={styles.manufacturerNumber}>
                  {t("articles.manufacturerLine", { number: article.manufacturerNumber })}
                </span>
              )}
            </td>
            <td className={tableStyles.labelled} data-label={t("articles.column.category")}>
              <Reference name={article.category.displayName} isActive={article.category.isActive} />
            </td>
            {!list && !compact && (
              <td className={tableStyles.numeric} data-label={t("articles.column.buyingPrice")}>
                {formatOptionalEuro(article.buyingPrice)}
              </td>
            )}
            <td className={tableStyles.numeric} data-label={t("articles.column.sellingPrice")}>
              {formatSellingPrice(article.sellingPrice)}
            </td>
            <td className={tableStyles.numeric} data-label={t("articles.column.stock")}>
              {/* Commission goods have no stock (feature 017, FR-018): a dash, not 0. */}
              {article.stockTotal === null ? "–" : formatQuantity(article.stockTotal)}
            </td>
            {!list && stockLocation !== undefined && (
              <td
                className={tableStyles.numeric}
                data-label={t("articles.column.stockAt", { location: stockLocation })}
              >
                {article.stockAtLocation !== undefined
                  ? formatQuantity(article.stockAtLocation)
                  : ""}
              </td>
            )}
            {list ? (
              <td
                className={`${tableStyles.actions} ${buttonCount === 4 ? styles.actionsWrap : ""}`}
              >
                {renderActions?.(article) /* US4 */}
              </td>
            ) : (
              !compact && (
                <td className={tableStyles.labelled} data-label={t("articles.column.status")}>
                  {article.isActive ? t("common.status.active") : t("common.status.inactive")}
                </td>
              )
            )}
            {!list && pick && (
              <td className={tableStyles.labelled} data-label={t("common.column.actions")}>
                {/* The checkout: an icon, named and titled "Auswählen" (the text would wrap in the narrow column). */}
                <button
                  type="button"
                  tabIndex={0}
                  className={compact ? styles.pickIcon : styles.pick}
                  aria-label={compact ? pick.label : undefined}
                  title={compact ? pick.label : undefined}
                  disabled={pick.activeOnly === true && !article.isActive}
                  onClick={() => pick.onPick(article)}
                >
                  {compact ? <PlusIcon size={20} /> : pick.label}
                </button>
              </td>
            )}
          </tr>
        ))}
      </tbody>
    </table>
  );
}
