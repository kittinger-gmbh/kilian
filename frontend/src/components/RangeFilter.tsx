import {
  useCallback,
  useEffect,
  useId,
  useLayoutEffect,
  useRef,
  useState,
  type CSSProperties,
  type InputHTMLAttributes,
} from "react";
import { t } from "../i18n/de";
import { FilterInput, WithSort, type FilterSort } from "./FilterControls";
import styles from "./RangeFilter.module.css";

interface RangeFilterProps {
  /** The column name, for example "VK": the placeholder of the field and the name of the popover. */
  text: string;
  /** The names of the two inputs, for example "VK von" and "VK bis". */
  fromLabel: string;
  toLabel: string;
  /** What the person typed (not yet applied). */
  from: string;
  to: string;
  onFromChange: (value: string) => void;
  onToChange: (value: string) => void;
  /** `false`: one field in the filter row of a table header that opens a popover. `true` (phones): both inputs with visible labels. */
  stacked: boolean;
  /** Called when the popover has closed (however): the page can put a reversed range in order. */
  onClose?: () => void;
  inputMode?: InputHTMLAttributes<HTMLInputElement>["inputMode"];
  sort?: FilterSort;
}

const MARGIN = 8;
const POPOVER_WIDTH = 224;

/** What the field shows: "{von} – {bis}", "ab {von}", "bis {bis}", or nothing while the range is empty. */
function summaryOf(from: string, to: string): string {
  const low = from.trim();
  const high = to.trim();
  if (low && high) return t("range.both", { from: low, to: high });
  if (low) return t("range.from", { value: low });
  if (high) return t("range.to", { value: high });
  return "";
}

/**
 * A from/to filter. In the filter row of a table it is one text-field-like button that shows the range and opens a small
 * popover with the two inputs when clicked (Escape, Enter, a second click or leaving it close the popover). On phones, where
 * the filters are stacked with visible labels, it is the two inputs directly.
 */
export function RangeFilter({
  text,
  fromLabel,
  toLabel,
  from,
  to,
  onFromChange,
  onToChange,
  stacked,
  onClose,
  inputMode,
  sort,
}: RangeFilterProps) {
  const uid = useId();
  const popoverId = `${uid}-popover`;
  const rootRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const firstRef = useRef<HTMLInputElement>(null);
  const [open, setOpen] = useState(false);
  const [style, setStyle] = useState<CSSProperties>();

  const close = useCallback(
    (returnFocus: boolean) => {
      setOpen(false);
      if (returnFocus) buttonRef.current?.focus();
      onClose?.();
    },
    [onClose],
  );

  // Under the field, kept inside the viewport; follows the field while the page scrolls or resizes.
  const place = useCallback(() => {
    const rect = buttonRef.current?.getBoundingClientRect();
    if (!rect) return;
    const viewWidth = document.documentElement.clientWidth || window.innerWidth;
    const width = Math.min(POPOVER_WIDTH, viewWidth - 2 * MARGIN);
    const left = Math.min(Math.max(rect.left, MARGIN), viewWidth - width - MARGIN);
    setStyle({ left, top: rect.bottom + 4, width });
  }, []);

  useLayoutEffect(() => {
    if (!open) return;
    place();
    window.addEventListener("resize", place);
    window.addEventListener("scroll", place, true);
    return () => {
      window.removeEventListener("resize", place);
      window.removeEventListener("scroll", place, true);
    };
  }, [open, place]);

  useEffect(() => {
    if (open) firstRef.current?.focus();
  }, [open]);

  if (stacked) {
    return (
      <>
        <FilterInput
          stacked
          text={fromLabel}
          inputMode={inputMode}
          value={from}
          onChange={(event) => onFromChange(event.target.value)}
        />
        <FilterInput
          stacked
          text={toLabel}
          inputMode={inputMode}
          value={to}
          sort={sort}
          onChange={(event) => onToChange(event.target.value)}
        />
      </>
    );
  }

  const summary = summaryOf(from, to);
  const name = t("filter.label", { name: text });
  const onInputKeyDown = (event: React.KeyboardEvent) => {
    if (event.key === "Enter" || event.key === "Escape") {
      event.preventDefault();
      close(true);
    }
  };
  return (
    <WithSort sort={sort} stacked={false}>
      <div
        ref={rootRef}
        className={styles.root}
        onBlur={(event) => {
          if (open && !rootRef.current?.contains(event.relatedTarget as Node | null)) {
            close(false);
          }
        }}
      >
        <button
          ref={buttonRef}
          type="button"
          tabIndex={0}
          className={styles.field}
          data-empty={summary === "" ? "true" : undefined}
          aria-haspopup="dialog"
          aria-expanded={open}
          aria-controls={open ? popoverId : undefined}
          aria-label={summary ? `${name}, ${summary}` : name}
          onClick={() => (open ? close(false) : setOpen(true))}
          onKeyDown={(event) => {
            if (event.key === "Escape" && open) {
              event.preventDefault();
              close(true);
            }
          }}
        >
          {summary || text}
        </button>
        {open && (
          <div
            id={popoverId}
            role="dialog"
            aria-label={name}
            className={styles.popover}
            style={style}
          >
            <label className={styles.row}>
              <span>{fromLabel}</span>
              <input
                ref={firstRef}
                type="text"
                className={styles.input}
                autoComplete="off"
                inputMode={inputMode}
                aria-label={t("filter.label", { name: fromLabel })}
                value={from}
                onChange={(event) => onFromChange(event.target.value)}
                onKeyDown={onInputKeyDown}
              />
            </label>
            <label className={styles.row}>
              <span>{toLabel}</span>
              <input
                type="text"
                className={styles.input}
                autoComplete="off"
                inputMode={inputMode}
                aria-label={t("filter.label", { name: toLabel })}
                value={to}
                onChange={(event) => onToChange(event.target.value)}
                onKeyDown={onInputKeyDown}
              />
            </label>
          </div>
        )}
      </div>
    </WithSort>
  );
}
