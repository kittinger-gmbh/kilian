import { useId, type ReactNode, type Ref } from "react";
import { t } from "../i18n/de";
import { PlusIcon } from "./Icons";
import styles from "./ListToolbar.module.css";

interface ListToolbarProps {
  /** Accessible name of the search input. */
  searchLabel: string;
  searchPlaceholder: string;
  search: string;
  onSearchChange: (value: string) => void;
  showInactive: boolean;
  onShowInactiveChange: (value: boolean) => void;
  /** Accessible name and tooltip of the add button. */
  addLabel: string;
  onAdd: () => void;
  /** Unavailable add button: `aria-disabled`, still focusable, `addDisabledReason` as tooltip. */
  addDisabled?: boolean;
  addDisabledReason?: string;
  addButtonRef?: Ref<HTMLButtonElement>;
  /** Buttons between the switch and the add button (for example expand and collapse all). */
  extraButtons?: ReactNode;
}

/** Search on the left; switch, extra buttons and the green add button on the right. */
export function ListToolbar({
  searchLabel,
  searchPlaceholder,
  search,
  onSearchChange,
  showInactive,
  onShowInactiveChange,
  addLabel,
  onAdd,
  addDisabled = false,
  addDisabledReason,
  addButtonRef,
  extraButtons,
}: ListToolbarProps) {
  const searchId = useId();
  const reasonId = useId();
  const reason = addDisabled ? addDisabledReason : undefined;
  return (
    <div className={styles.listToolbar}>
      <div className={styles.search}>
        <label htmlFor={searchId} className={styles.visuallyHidden}>
          {searchLabel}
        </label>
        <input
          id={searchId}
          type="search"
          value={search}
          placeholder={searchPlaceholder}
          autoComplete="off"
          onChange={(e) => onSearchChange(e.target.value)}
        />
      </div>
      <label className={styles.switch}>
        <input
          type="checkbox"
          role="switch"
          checked={showInactive}
          onChange={(e) => onShowInactiveChange(e.target.checked)}
        />
        <span>{t("common.showInactive")}</span>
      </label>
      {extraButtons && <div className={styles.extra}>{extraButtons}</div>}
      <button
        ref={addButtonRef}
        type="button"
        className={styles.addButton}
        aria-label={addLabel}
        title={reason ?? addLabel}
        aria-disabled={addDisabled ? "true" : undefined}
        aria-describedby={reason ? reasonId : undefined}
        onClick={addDisabled ? undefined : onAdd}
      >
        <PlusIcon />
      </button>
      {reason && (
        <span id={reasonId} className={styles.visuallyHidden}>
          {reason}
        </span>
      )}
    </div>
  );
}
