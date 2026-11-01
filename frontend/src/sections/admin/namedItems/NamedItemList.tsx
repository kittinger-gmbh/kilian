import type { ReactNode } from "react";
import { Link } from "react-router";
import { t } from "../../../i18n/de";
import styles from "../../../components/ListTable.module.css";
import notes from "./NamedItems.module.css";
import { directionText, fixedNote, text, type NamedItemConfig } from "./namedItemConfig";
import type { NamedItem } from "./useNamedItems";

interface NamedItemListProps {
  config: NamedItemConfig;
  /** Rows in the order given (the server sorts by name). */
  items: readonly NamedItem[];
  /** Per-row action buttons; not rendered for fixed rows. */
  renderActions?: (item: NamedItem) => ReactNode;
}

/**
 * One semantic table with the columns Name and Aktionen; below 768 px the same markup is laid out as cards via CSS.
 * Inactive rows show the badge "Deaktiviert" next to the name; fixed movement reasons show "Fest" and their note.
 */
export function NamedItemList({ config, items, renderActions }: NamedItemListProps) {
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{text(config, "title")}</caption>
      <thead>
        <tr>
          <th scope="col">{text(config, "column.name")}</th>
          {config.correctionDirection && (
            <th scope="col" className={styles.secondary}>
              {text(config, "column.correctionDirection")}
            </th>
          )}
          <th scope="col" className={styles.actionsHeader}>
            {t("common.column.actions")}
          </th>
        </tr>
      </thead>
      <tbody>
        {items.map((item) => {
          const fixed = config.fixed && item.fixedKind != null;
          return (
            <tr key={item.id}>
              <th scope="row" className={styles.name}>
                <span className={styles.nameText}>
                  <Link className={styles.nameLink} to={`${config.listPath}/${item.id}`}>
                    {item.name}
                  </Link>
                </span>
                {!item.isActive && (
                  <span className={styles.badge}>{t("common.status.inactive")}</span>
                )}
                {fixed && <span className={styles.badge}>{text(config, "fixed.badge")}</span>}
                {fixed && <span className={notes.note}>{fixedNote()}</span>}
              </th>
              {config.correctionDirection && (
                <td
                  className={styles.labelled}
                  data-label={text(config, "column.correctionDirection")}
                >
                  {fixed ? "—" : directionText(item.correctionDirection ?? "both")}
                </td>
              )}
              <td className={styles.actions}>{fixed ? null : renderActions?.(item)}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
