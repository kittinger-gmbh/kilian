import tableStyles from "../../components/ListTable.module.css";
import { t } from "../../i18n/de";
import styles from "./EanCell.module.css";

/** The EAN column of the inventory tables: the first EAN, "+n" for the others (all in the title), "–" without. */
export function EanCell({ eans, label }: { eans: readonly string[]; label: string }) {
  const [first, ...rest] = eans;
  return (
    <td
      className={`${tableStyles.labelled} ${styles.ean}`}
      data-label={label}
      title={eans.length > 1 ? eans.join(", ") : undefined}
    >
      {first === undefined ? (
        t("inventory.ean.none")
      ) : (
        <>
          <span className={styles.code}>{first}</span>
          {rest.length > 0 && (
            <span className={styles.more}>{t("inventory.ean.more", { n: rest.length })}</span>
          )}
        </>
      )}
    </td>
  );
}
