import { useId, useRef, type ReactNode, type Ref } from "react";
import { Link } from "react-router";
import { t } from "../i18n/de";
import { CameraScanButton } from "./camera/CameraScanButton";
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
  /** Accessible name and tooltip of the add button; without it there is no add button. */
  addLabel?: string;
  onAdd?: () => void;
  /** The add button is a link to this address instead of a button (it needs a router). */
  addHref?: string;
  /** Unavailable add button: `aria-disabled`, still focusable, `addDisabledReason` as tooltip. */
  addDisabled?: boolean;
  addDisabledReason?: string;
  addButtonRef?: Ref<HTMLButtonElement>;
  /** Buttons between the switch and the add button (for example expand and collapse all). */
  extraButtons?: ReactNode;
  /** Controls between the search field and the switch (for example quick filters). */
  filters?: ReactNode;
  /** Given: a camera button right of the search field; a code is delivered like typed digits. */
  onCode?: (digits: string) => void;
}

/** Search on the left; switch, extra buttons and the primary add button on the right. */
export function ListToolbar({
  searchLabel,
  searchPlaceholder,
  search,
  onSearchChange,
  showInactive,
  onShowInactiveChange,
  addLabel,
  onAdd,
  addHref,
  addDisabled = false,
  addDisabledReason,
  addButtonRef,
  extraButtons,
  filters,
  onCode,
}: ListToolbarProps) {
  const searchId = useId();
  const reasonId = useId();
  const searchInput = useRef<HTMLInputElement>(null);
  const reason = addDisabled ? addDisabledReason : undefined;
  return (
    <div className={styles.listToolbar}>
      <div className={styles.search}>
        <label htmlFor={searchId} className={styles.visuallyHidden}>
          {searchLabel}
        </label>
        <div className={styles.searchRow}>
          <input
            ref={searchInput}
            id={searchId}
            type="search"
            value={search}
            placeholder={searchPlaceholder}
            autoComplete="off"
            onChange={(e) => onSearchChange(e.target.value)}
          />
          {onCode && (
            <CameraScanButton
              mode="once"
              onCode={onCode}
              onClose={() => searchInput.current?.focus()}
            />
          )}
        </div>
      </div>
      {filters}
      <label className={styles.switch}>
        <input
          type="checkbox"
          role="switch"
          aria-checked={showInactive}
          checked={showInactive}
          onChange={(e) => onShowInactiveChange(e.target.checked)}
        />
        <span>{t("common.showInactive")}</span>
      </label>
      {extraButtons && <div className={styles.extra}>{extraButtons}</div>}
      {addLabel !== undefined &&
        (addHref !== undefined ? (
          <Link to={addHref} className={styles.addButton} aria-label={addLabel} title={addLabel}>
            <PlusIcon />
            <span className={styles.addLabel}>{addLabel}</span>
          </Link>
        ) : (
          <button
            ref={addButtonRef}
            type="button"
            tabIndex={0}
            className={styles.addButton}
            aria-label={addLabel}
            title={reason ?? addLabel}
            aria-disabled={addDisabled ? "true" : undefined}
            aria-describedby={reason ? reasonId : undefined}
            onClick={addDisabled ? undefined : onAdd}
          >
            <PlusIcon />
            <span className={styles.addLabel}>{addLabel}</span>
          </button>
        ))}
      {reason && (
        <span id={reasonId} className={styles.visuallyHidden}>
          {reason}
        </span>
      )}
    </div>
  );
}
