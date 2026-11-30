import { t } from "../../i18n/de";
import styles from "./Pagination.module.css";

interface PaginationProps {
  /** The current page, 1-based. */
  page: number;
  pageCount: number;
  onPageChange: (page: number) => void;
}

/**
 * The entries of the page bar: the first and the last page, the current page and its neighbours.
 * A gap is "gap"; a gap that would hide exactly one page shows that page instead.
 */
export function pageItems(page: number, pageCount: number): (number | "gap")[] {
  const shown = [...new Set([1, pageCount, page - 1, page, page + 1])]
    .filter((item) => item >= 1 && item <= pageCount)
    .sort((a, b) => a - b);
  const items: (number | "gap")[] = [];
  shown.forEach((item, index) => {
    const previous = shown[index - 1];
    if (previous !== undefined && item - previous === 2) {
      items.push(previous + 1);
    } else if (previous !== undefined && item - previous > 2) {
      items.push("gap");
    }
    items.push(item);
  });
  return items;
}

/** Page navigation below a table (`nav`, "Seitennavigation"); hidden when there is one page. */
export function Pagination({ page, pageCount, onPageChange }: PaginationProps) {
  if (pageCount <= 1) {
    return null;
  }
  return (
    <nav aria-label={t("pagination.label")} className={styles.nav}>
      <ul className={styles.list}>
        <li>
          <button
            type="button"
            tabIndex={0}
            className={styles.step}
            disabled={page <= 1}
            onClick={() => onPageChange(page - 1)}
          >
            {t("pagination.previous")}
          </button>
        </li>
        {pageItems(page, pageCount).map((item, index) =>
          item === "gap" ? (
            <li key={`gap-${index}`} className={styles.gap}>
              …
            </li>
          ) : (
            <li key={item}>
              <button
                type="button"
                tabIndex={0}
                className={styles.page}
                aria-current={item === page ? "page" : undefined}
                onClick={() => onPageChange(item)}
              >
                {item}
              </button>
            </li>
          ),
        )}
        <li>
          <button
            type="button"
            tabIndex={0}
            className={styles.step}
            disabled={page >= pageCount}
            onClick={() => onPageChange(page + 1)}
          >
            {t("pagination.next")}
          </button>
        </li>
      </ul>
    </nav>
  );
}
