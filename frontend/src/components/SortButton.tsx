import { t } from "../i18n/de";
import { SortAscIcon, SortDescIcon, SortOffIcon } from "./Icons";
import type { SortDirection } from "./sortState";
import styles from "./SortButton.module.css";

interface SortButtonProps {
  /** The column name, for example "Lieferant"; it is part of the accessible name. */
  column: string;
  state: "off" | SortDirection;
  /** Called on every activation; the caller moves to `nextSort(...)`. */
  onChange: () => void;
  /** 32x32 px instead of 44x44: in the filter row of a table header, where width is scarce (not on phones). */
  compact?: boolean;
}

/** Icon button beside a filter field: sorts the list by that column (off, ascending, descending). */
export function SortButton({ column, state, onChange, compact = false }: SortButtonProps) {
  // The name is the next action: off → ascending → descending → off.
  const label =
    state === "off"
      ? t("sort.asc", { column })
      : state === "asc"
        ? t("sort.desc", { column })
        : t("sort.off", { column });
  return (
    <button
      type="button"
      tabIndex={0}
      className={compact ? `${styles.button} ${styles.compact}` : styles.button}
      data-state={state}
      aria-label={label}
      title={label}
      onClick={onChange}
    >
      {state === "asc" ? (
        <SortAscIcon size={compact ? 20 : 24} />
      ) : state === "desc" ? (
        <SortDescIcon size={compact ? 20 : 24} />
      ) : (
        <SortOffIcon size={compact ? 20 : 24} />
      )}
    </button>
  );
}
