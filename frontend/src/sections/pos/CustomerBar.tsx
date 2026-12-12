import { useState } from "react";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { t } from "../../i18n/de";
import { CustomerSearchDialog } from "./CustomerSearchDialog";
import type { CustomerSnapshot, TillCustomer } from "./types";
import styles from "./CustomerBar.module.css";

export interface CustomerBarProps {
  customer: CustomerSnapshot;
  /** A card payment runs: "Kunde wechseln" and "Entfernen" are disabled (FR-027). */
  locked: boolean;
  onRemove: () => void;
  /** The confirmed replacement. */
  onReplace: (customer: TillCustomer) => void;
}

const percentText = (percent: number) => String(percent).replace(".", ",");

/**
 * The customer bar above the basket (ui-routes.md "Kassa", design-guidelines 3s): name, level with its percentage, "Kunde
 * wechseln" (search, then a confirmation) and "Entfernen".
 */
export function CustomerBar({ customer, locked, onRemove, onReplace }: CustomerBarProps) {
  const [searchOpen, setSearchOpen] = useState(false);
  const [replacement, setReplacement] = useState<TillCustomer | null>(null);

  return (
    <section className={styles.bar} aria-label={t("pos.customer.bar")}>
      <div className={styles.who}>
        <span className={styles.name}>{customer.displayName}</span>
        <span className={styles.level}>
          {customer.discountLevelName === null
            ? t("pos.customer.levelNone")
            : t("pos.customer.level", {
                name: customer.discountLevelName,
                percent: percentText(customer.discountPercent),
              })}
        </span>
      </div>
      <div className={styles.actions}>
        <button
          type="button"
          tabIndex={0}
          className={styles.action}
          data-touch="primary"
          disabled={locked}
          onClick={() => setSearchOpen(true)}
        >
          {t("pos.customer.change")}
        </button>
        <button
          type="button"
          tabIndex={0}
          className={styles.action}
          data-touch="primary"
          disabled={locked}
          onClick={onRemove}
        >
          {t("pos.customer.remove")}
        </button>
      </div>
      <CustomerSearchDialog
        open={searchOpen}
        onPick={(picked) => {
          setSearchOpen(false);
          setReplacement(picked);
        }}
        onClose={() => setSearchOpen(false)}
      />
      <ConfirmDialog
        open={replacement !== null}
        title={t("pos.customer.replace.title")}
        body={
          <p>
            {t("pos.customer.replace.body", {
              old: customer.displayName,
              new: replacement?.displayName ?? "",
            })}
          </p>
        }
        confirmLabel={t("pos.customer.replace.confirm")}
        tone="accent"
        onCancel={() => setReplacement(null)}
        onConfirm={async () => {
          if (replacement !== null) {
            onReplace(replacement);
          }
          setReplacement(null);
          return false;
        }}
      />
    </section>
  );
}
