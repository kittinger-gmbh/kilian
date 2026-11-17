import {
  useCallback,
  useEffect,
  useId,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
  type KeyboardEvent,
} from "react";
import { t } from "../i18n/de";
import { ChevronDownIcon } from "./Icons";
import styles from "./SearchableSelect.module.css";

export interface SelectOption {
  value: string;
  label: string;
  /** `false`: shown as "{label} (deaktiviert)". */
  isActive?: boolean;
}

export interface SelectGroup {
  /** The group header; without it the options stand alone. */
  label?: string;
  options: readonly SelectOption[];
}

export interface SearchableSelectProps {
  /** Id of the combobox element (a visible `<label htmlFor>` can point to it). */
  id?: string;
  /** Plain-text name of the control; it is the accessible name unless `labelledBy` names a visible label. */
  label: string;
  /** Id of a visible label element; the combobox is named by it plus the current choice. */
  labelledBy?: string;
  describedBy?: string;
  /** Marks the combobox `aria-invalid` (a red border); forms set it for a field with an error. */
  invalid?: boolean;
  value: string;
  onChange: (value: string) => void;
  /** Options without a group header (shown first). */
  options?: readonly SelectOption[];
  /** Option groups with headers (like `<optgroup>`). */
  groups?: readonly SelectGroup[];
  /** The "Alle …" entry (first; only while the search is empty); choosing it sets `allValue`. */
  allLabel?: string;
  allValue?: string;
  /** Shown when the value matches no option (and is not `allValue`). */
  placeholder?: string;
  disabled?: boolean;
  className?: string;
}

interface Entry {
  value: string;
  text: string;
}

interface Placement {
  style: CSSProperties;
}

const MARGIN = 8;
const MIN_WIDTH = 256;
const MAX_HEIGHT = 384;

/** Text for matching: a no-break space counts as a space (formatted rates and amounts contain one). */
const foldForSearch = (text: string) => text.replace(/\u00a0/g, " ").toLocaleLowerCase("de");

const labelOf = (option: SelectOption) =>
  option.isActive === false ? t("select.option.inactive", { name: option.label }) : option.label;

/**
 * A drop-down with a search box at the top that filters the options (case-insensitive substring).
 * A select-only combobox (`aria-haspopup="listbox"`) opens a popup with a text field and a listbox
 * (WAI-ARIA APG: arrows, Home/End with an empty search, Enter, Escape returns focus to the combobox,
 * typing on it starts a search). The trigger is a `div` with `tabindex="0"`, not a `<button>`: Safari
 * leaves native buttons out of the Tab order by default. Because a `<label for>` cannot focus a `div`,
 * a click on the label named by `labelledBy` is forwarded to the trigger. The popup is positioned fixed and kept inside the viewport.
 */
export function SearchableSelect({
  id,
  label,
  labelledBy,
  describedBy,
  invalid,
  value,
  onChange,
  options = [],
  groups = [],
  allLabel,
  allValue = "",
  placeholder,
  disabled = false,
  className,
}: SearchableSelectProps) {
  const uid = useId();
  const buttonId = id ?? `${uid}-button`;
  const listId = `${uid}-list`;
  const hiddenLabelId = `${uid}-label`;
  const valueId = `${uid}-value`;
  const rootRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLDivElement>(null);
  const popupRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const [active, setActive] = useState(0);
  const [placement, setPlacement] = useState<Placement | null>(null);

  const allGroups = useMemo<readonly SelectGroup[]>(
    () => [{ options }, ...groups].filter((group) => group.options.length > 0),
    [options, groups],
  );

  const selectedText = useMemo(() => {
    for (const group of allGroups) {
      const found = group.options.find((option) => option.value === value);
      if (found) return labelOf(found);
    }
    if (allLabel !== undefined && value === allValue) return allLabel;
    return placeholder ?? "";
  }, [allGroups, allLabel, allValue, placeholder, value]);

  const needle = foldForSearch(query.trim());
  const visibleGroups = useMemo(
    () =>
      allGroups
        .map((group) => ({
          label: group.label,
          entries: group.options
            .map((option) => ({ value: option.value, text: labelOf(option) }))
            .filter((entry) => needle === "" || foldForSearch(entry.text).includes(needle)),
        }))
        .filter((group) => group.entries.length > 0),
    [allGroups, needle],
  );
  const showAll = allLabel !== undefined && needle === "";
  /** Every selectable entry in display order; the index is the position in the listbox. */
  const flat = useMemo<Entry[]>(
    () => [
      ...(showAll ? [{ value: allValue, text: allLabel }] : []),
      ...visibleGroups.flatMap((group) => group.entries),
    ],
    [showAll, allValue, allLabel, visibleGroups],
  );
  const optionId = (index: number) => `${uid}-option-${index}`;

  const openPopup = useCallback(
    (initialQuery: string) => {
      const entries: Entry[] = [
        ...(allLabel !== undefined && initialQuery === ""
          ? [{ value: allValue, text: allLabel }]
          : []),
        ...allGroups.flatMap((group) =>
          group.options.map((option) => ({ value: option.value, text: labelOf(option) })),
        ),
      ];
      const index = initialQuery === "" ? entries.findIndex((entry) => entry.value === value) : 0;
      setQuery(initialQuery);
      setActive(Math.max(index, 0));
      setOpen(true);
    },
    [allGroups, allLabel, allValue, value],
  );

  const close = useCallback(
    (returnFocus: boolean) => {
      setOpen(false);
      setQuery("");
      setPlacement(null);
      if (returnFocus) document.getElementById(buttonId)?.focus();
    },
    [buttonId],
  );

  const choose = (entry: Entry) => {
    onChange(entry.value);
    close(true);
  };

  // Keeps the popup inside the viewport: under the button, or above it when there is no room below.
  const place = useCallback(() => {
    const button = buttonRef.current;
    if (!button) return;
    const rect = button.getBoundingClientRect();
    const viewWidth = document.documentElement.clientWidth || window.innerWidth;
    const viewHeight = window.innerHeight;
    const width = Math.min(Math.max(rect.width, MIN_WIDTH), viewWidth - 2 * MARGIN);
    const left = Math.min(Math.max(rect.left, MARGIN), viewWidth - width - MARGIN);
    const below = viewHeight - rect.bottom - MARGIN;
    const above = rect.top - MARGIN;
    const up = below < 200 && above > below;
    const maxHeight = Math.max(144, Math.min(up ? above : below, MAX_HEIGHT));
    setPlacement({
      style: {
        left,
        width,
        maxHeight,
        ...(up ? { bottom: viewHeight - rect.top + 4 } : { top: rect.bottom + 4 }),
      },
    });
  }, []);

  useLayoutEffect(() => {
    if (!open) return;
    place();
    const onMove = (event: Event) => {
      if (event.target instanceof Node && popupRef.current?.contains(event.target)) return;
      place();
    };
    window.addEventListener("resize", onMove);
    window.addEventListener("scroll", onMove, true);
    return () => {
      window.removeEventListener("resize", onMove);
      window.removeEventListener("scroll", onMove, true);
    };
  }, [open, place]);

  useEffect(() => {
    if (!open) return;
    inputRef.current?.focus();
    const onPointerDown = (event: Event) => {
      if (event.target instanceof Node && !rootRef.current?.contains(event.target)) {
        close(false);
      }
    };
    document.addEventListener("pointerdown", onPointerDown);
    return () => document.removeEventListener("pointerdown", onPointerDown);
  }, [open, close]);

  useEffect(() => {
    if (open) document.getElementById(optionId(active))?.scrollIntoView?.({ block: "nearest" });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [open, active]);

  // `<label for>` only focuses labelable elements; forward a click on the visible label to the combobox.
  useEffect(() => {
    if (labelledBy === undefined || disabled) return;
    const labelElement = document.getElementById(labelledBy);
    if (!labelElement) return;
    const onLabelClick = () => buttonRef.current?.focus();
    labelElement.addEventListener("click", onLabelClick);
    return () => labelElement.removeEventListener("click", onLabelClick);
  }, [labelledBy, disabled]);

  const onButtonKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (disabled) return;
    if (
      event.key === "ArrowDown" ||
      event.key === "ArrowUp" ||
      event.key === "Enter" ||
      event.key === " "
    ) {
      event.preventDefault();
      openPopup("");
    } else if (event.key.length === 1 && !event.ctrlKey && !event.metaKey && !event.altKey) {
      event.preventDefault();
      openPopup(event.key);
    }
  };

  const onInputKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    const last = flat.length - 1;
    switch (event.key) {
      case "ArrowDown":
        event.preventDefault();
        setActive((current) => Math.min(current + 1, last));
        break;
      case "ArrowUp":
        event.preventDefault();
        setActive((current) => Math.max(current - 1, 0));
        break;
      case "PageDown":
        event.preventDefault();
        setActive((current) => Math.min(current + 10, last));
        break;
      case "PageUp":
        event.preventDefault();
        setActive((current) => Math.max(current - 10, 0));
        break;
      case "Home":
        if (query === "") {
          event.preventDefault();
          setActive(0);
        }
        break;
      case "End":
        if (query === "") {
          event.preventDefault();
          setActive(Math.max(last, 0));
        }
        break;
      case "Enter": {
        event.preventDefault();
        const entry = flat[active];
        if (entry) choose(entry);
        break;
      }
      case "Escape":
        event.preventDefault();
        event.stopPropagation();
        close(true);
        break;
      case "Tab":
        close(false);
        break;
      default:
    }
  };

  let index = -1;
  const renderEntry = (entry: Entry) => {
    index += 1;
    const position = index;
    const selected = entry.value === value;
    return (
      <div
        key={`${entry.value}-${position}`}
        id={optionId(position)}
        role="option"
        aria-selected={selected}
        className={`${styles.option} ${position === active ? styles.active : ""}`}
        onMouseDown={(event) => event.preventDefault()}
        onMouseMove={() => setActive(position)}
        onClick={() => choose(entry)}
        // Focus stays in the search field (aria-activedescendant); the handler only satisfies the role.
        tabIndex={-1}
        onKeyDown={(event) => {
          if (event.key === "Enter") choose(entry);
        }}
      >
        {entry.text}
      </div>
    );
  };

  const labelId = labelledBy ?? hiddenLabelId;
  return (
    <div
      ref={rootRef}
      className={`${styles.root} ${className ?? ""}`}
      onBlur={(event) => {
        if (open && !rootRef.current?.contains(event.relatedTarget as Node | null)) {
          close(false);
        }
      }}
    >
      {labelledBy === undefined && (
        <span id={hiddenLabelId} className={styles.visuallyHidden}>
          {label}
        </span>
      )}
      {/* A disabled combobox is left out of the Tab order on purpose (no tabindex, aria-disabled). */}
      {/* eslint-disable-next-line jsx-a11y/interactive-supports-focus */}
      <div
        ref={buttonRef}
        id={buttonId}
        role="combobox"
        tabIndex={disabled ? undefined : 0}
        className={styles.button}
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? listId : undefined}
        aria-labelledby={`${labelId} ${valueId}`}
        aria-describedby={describedBy}
        aria-invalid={invalid ? true : undefined}
        aria-disabled={disabled ? true : undefined}
        onClick={() => {
          if (disabled) return;
          if (open) close(false);
          else openPopup("");
        }}
        onKeyDown={onButtonKeyDown}
      >
        <span id={valueId} className={styles.value}>
          {selectedText}
        </span>
        <ChevronDownIcon size={18} />
      </div>
      {open && (
        <div ref={popupRef} className={styles.popup} style={placement?.style}>
          <input
            ref={inputRef}
            type="text"
            className={styles.search}
            autoComplete="off"
            aria-label={t("select.search", { label })}
            aria-controls={listId}
            aria-activedescendant={flat.length > 0 ? optionId(active) : undefined}
            value={query}
            onChange={(event) => {
              setQuery(event.target.value);
              setActive(0);
            }}
            onKeyDown={onInputKeyDown}
          />
          <div id={listId} role="listbox" aria-label={label} className={styles.list}>
            {flat.length === 0 && (
              <div
                role="option"
                aria-selected={false}
                aria-disabled="true"
                className={styles.noMatches}
              >
                {t("select.noMatches")}
              </div>
            )}
            {showAll && renderEntry({ value: allValue, text: allLabel })}
            {visibleGroups.map((group, groupIndex) =>
              group.label === undefined ? (
                group.entries.map(renderEntry)
              ) : (
                <div
                  key={`${group.label}-${groupIndex}`}
                  role="group"
                  aria-labelledby={`${uid}-group-${groupIndex}`}
                >
                  <div id={`${uid}-group-${groupIndex}`} className={styles.groupHeader}>
                    {group.label}
                  </div>
                  {group.entries.map(renderEntry)}
                </div>
              ),
            )}
          </div>
        </div>
      )}
    </div>
  );
}
