import { useEffect, useId, useRef, useState, type KeyboardEvent } from "react";
import { t } from "../../i18n/de";
import { formatForDisplay } from "../../lib/ean";
import { formatQuantity } from "../../lib/formatQuantity";
import { shortenForButton } from "./CreateArticlePrompt";
import type { LookupArticle } from "./types";
import styles from "./LookupPreviewDialog.module.css";
import { Badge } from "../../components/Badge";

export interface LookupPreviewDialogProps {
  open: boolean;
  input: string;
  matches: LookupArticle[];
  /** All matches; above the shown ones the dialog says so. */
  matchCount: number;
  /** Delivery: the total stock; transfer and correction: the stock at the chosen location. */
  stockOf: "total" | "location";
  onSelect: (article: LookupArticle) => void;
  /** Present for deliveries only: the two create buttons, with the input as name or as manufacturer number. */
  onCreate?: (prefill: { name: string } | { manufacturerNumber: string }) => void;
  onCancel: () => void;
}

/**
 * The text hits of a lookup as a grid: arrow keys move the selection, Enter or a click adds the article and closes
 * (ui-routes, "Dialogs" → "Lookup preview").
 */
export function LookupPreviewDialog({
  open,
  input,
  matches,
  matchCount,
  stockOf,
  onSelect,
  onCreate,
  onCancel,
}: LookupPreviewDialogProps) {
  const dialogRef = useRef<HTMLDialogElement>(null);
  const rows = useRef<(HTMLTableRowElement | null)[]>([]);
  const titleId = useId();
  const hintId = useId();
  const [active, setActive] = useState(0);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    if (open && !dialog.hasAttribute("open")) {
      dialog.showModal();
      setActive(0);
      rows.current[0]?.focus();
    } else if (!open && dialog.hasAttribute("open")) {
      dialog.close();
    }
  }, [open]);

  const move = (index: number) => {
    const next = Math.min(Math.max(index, 0), matches.length - 1);
    setActive(next);
    rows.current[next]?.focus();
  };

  const onKeyDown = (event: KeyboardEvent<HTMLTableElement>) => {
    if (event.key === "ArrowDown") {
      event.preventDefault();
      move(active + 1);
    } else if (event.key === "ArrowUp") {
      event.preventDefault();
      move(active - 1);
    } else if (event.key === "Enter") {
      const article = matches[active];
      if (article) {
        event.preventDefault();
        onSelect(article);
      }
    }
  };

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onCancel={(event) => {
        event.preventDefault();
        onCancel();
      }}
    >
      {open && (
        <>
          <h2 id={titleId} className={styles.title}>
            {t("stock.preview.title", { input })}
          </h2>
          <p id={hintId} className={styles.hint}>
            {t("stock.preview.hint")}
          </p>
          <div className={styles.scroll}>
            <table
              role="grid"
              aria-describedby={hintId}
              className={styles.table}
              onKeyDown={onKeyDown}
            >
              <thead>
                <tr>
                  <th scope="col" className={styles.manufacturer}>
                    {t("stock.preview.column.manufacturerNumber")}
                  </th>
                  <th scope="col">{t("stock.preview.column.name")}</th>
                  <th scope="col">{t("stock.preview.column.category")}</th>
                  <th scope="col">{t("stock.preview.column.eans")}</th>
                  <th scope="col" className={styles.stock}>
                    {t("stock.preview.column.stock")}
                  </th>
                </tr>
              </thead>
              <tbody>
                {matches.map((article, index) => {
                  const stock = Number(
                    stockOf === "total" ? article.stockTotal : (article.stockAtLocation ?? 0),
                  );
                  return (
                    <tr
                      key={article.id}
                      ref={(element) => {
                        rows.current[index] = element;
                      }}
                      role="row"
                      aria-selected={index === active}
                      tabIndex={index === active ? 0 : -1}
                      className={index === active ? styles.active : undefined}
                      onClick={() => onSelect(article)}
                      onFocus={() => setActive(index)}
                    >
                      <td role="gridcell" className={styles.manufacturer}>
                        {article.manufacturerNumber ?? "—"}
                      </td>
                      <td role="gridcell">
                        {article.name}
                        {!article.isActive && <Badge> {t("stock.badge.inactive")}</Badge>}
                      </td>
                      <td role="gridcell">{article.categoryDisplayName}</td>
                      <td role="gridcell">{article.eans.map(formatForDisplay).join(", ")}</td>
                      <td role="gridcell" className={styles.stock}>
                        {formatQuantity(stock)}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {matchCount > matches.length && (
            <p className={styles.more}>{t("stock.preview.more", { count: matchCount })}</p>
          )}
          <div className={styles.actions}>
            {onCreate && (
              <>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.outline}
                  onClick={() => onCreate({ name: input })}
                >
                  {t("stock.create.byName", { input: shortenForButton(input) })}
                </button>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.outline}
                  onClick={() => onCreate({ manufacturerNumber: input })}
                >
                  {t("stock.create.byManufacturerNumber", { input: shortenForButton(input) })}
                </button>
              </>
            )}
            <button type="button" tabIndex={0} className={styles.cancel} onClick={onCancel}>
              {t("common.cancel")}
            </button>
          </div>
        </>
      )}
    </dialog>
  );
}
