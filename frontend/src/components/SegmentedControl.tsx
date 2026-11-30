import { useRef, type KeyboardEvent } from "react";
import styles from "./SegmentedControl.module.css";

interface SegmentedControlProps<T extends string | number> {
  /** The accessible name of the group (shown as a caption above the segments). */
  label: string;
  /** `disabled` makes one segment inert (a card segment while the terminal is unusable). */
  options: { value: T; label: string; disabled?: boolean }[];
  value: T;
  onChange: (value: T) => void;
  /** All segments are inert (not focusable, no selection); the checked one stays visible. */
  disabled?: boolean;
}

/**
 * A single-choice control as a row of segments (`radiogroup` of `radio` buttons). Roving tabindex: Tab enters on the
 * checked option and leaves the group; the arrow keys move and select with wrap-around, Home/End jump to the ends.
 * The checked segment is marked by weight, a filled background and an underline, never by colour alone.
 */
export function SegmentedControl<T extends string | number>({
  label,
  options,
  value,
  onChange,
  disabled = false,
}: SegmentedControlProps<T>) {
  const refs = useRef<(HTMLButtonElement | null)[]>([]);

  function select(index: number) {
    const target = options[index];
    if (!target || target.disabled) return;
    refs.current[index]?.focus();
    if (target.value !== value) onChange(target.value);
  }

  function onKeyDown(event: KeyboardEvent<HTMLButtonElement>, index: number) {
    const last = options.length - 1;
    let next: number;
    switch (event.key) {
      case "ArrowRight":
      case "ArrowDown":
        next = index === last ? 0 : index + 1;
        break;
      case "ArrowLeft":
      case "ArrowUp":
        next = index === 0 ? last : index - 1;
        break;
      case "Home":
        next = 0;
        break;
      case "End":
        next = last;
        break;
      default:
        return;
    }
    event.preventDefault();
    select(next);
  }

  const checkedIndex = options.findIndex((option) => option.value === value);
  const tabbable = checkedIndex === -1 ? 0 : checkedIndex;

  return (
    <div className={styles.wrapper}>
      <span className={styles.caption} aria-hidden="true">
        {label}
      </span>
      <div
        role="radiogroup"
        aria-label={label}
        aria-disabled={disabled || undefined}
        className={styles.group}
      >
        {options.map((option, index) => {
          const checked = index === checkedIndex;
          return (
            <button
              key={String(option.value)}
              ref={(element) => {
                refs.current[index] = element;
              }}
              type="button"
              role="radio"
              aria-checked={checked}
              disabled={disabled || option.disabled}
              tabIndex={index === tabbable ? 0 : -1}
              className={styles.segment}
              onClick={() => select(index)}
              onKeyDown={(event) => onKeyDown(event, index)}
            >
              {option.label}
            </button>
          );
        })}
      </div>
    </div>
  );
}
