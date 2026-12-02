import { useState, useSyncExternalStore } from "react";
import { NumberPad } from "../../components/NumberPad";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { DENOMINATIONS, parseCount, subtotalCents, type DenominationCounts } from "./denominations";
import type { DenominationKey } from "./posMath";
import styles from "./DenominationCount.module.css";

export interface DenominationCountProps {
  counts: DenominationCounts;
  onChange: (counts: DenominationCounts) => void;
  /** Enter in the last count field (Enter in the others moves to the next field). */
  onEnter?: () => void;
}

const COARSE_QUERY = "(pointer: coarse)";
/** The longest count a field takes: five digits, far beyond any cash drawer. */
const MAX_DIGITS = 5;

function useCoarsePointer(): boolean {
  return useSyncExternalStore(
    (callback) => {
      const list = window.matchMedia(COARSE_QUERY);
      list.addEventListener("change", callback);
      return () => list.removeEventListener("change", callback);
    },
    () => window.matchMedia(COARSE_QUERY).matches,
  );
}

/**
 * The denomination grid of the closing screen (ui-routes.md "Day closing", guideline 3p): one row per note and coin,
 * largest first, with a 56 px count field (whole numbers), "−" and "+" steps (pointer only, skipped by Tab so Tab runs from field to field) and the row total. On a coarse pointer a tap
 * on the field opens the integer number pad; a hardware keyboard types into the field directly. The counts are a
 * frontend helper: the parent sums them and sends only the total.
 */
export function DenominationCount({ counts, onChange, onEnter }: DenominationCountProps) {
  const coarse = useCoarsePointer();
  const [pad, setPad] = useState<{ id: DenominationKey; value: string } | null>(null);

  const setCount = (id: DenominationKey, count: number) => {
    const next = { ...counts };
    if (count > 0) {
      next[id] = count;
    } else {
      delete next[id];
    }
    onChange(next);
  };

  const closePad = () => {
    if (pad) {
      setCount(pad.id, parseCount(pad.value) ?? 0);
    }
    setPad(null);
  };

  const padLabel = pad ? DENOMINATIONS.find((row) => row.id === pad.id) : undefined;

  return (
    <div className={styles.grid} role="group" aria-label={t("pos.closing.denomination")}>
      {[
        DENOMINATIONS.filter((row) => row.id.startsWith("n")),
        DENOMINATIONS.filter((row) => row.id.startsWith("c")),
      ].map((rows, column) => (
        <div key={column === 0 ? "notes" : "coins"} className={styles.column}>
          {rows.map((row) => {
            const index = DENOMINATIONS.indexOf(row);
            const count = counts[row.id] ?? 0;
            const label = t(row.labelKey);
            const inputId = `denomination-${row.id}`;
            return (
              <div key={row.id} className={styles.row}>
                <label htmlFor={inputId} className={styles.label}>
                  {label}
                </label>
                <button
                  type="button"
                  tabIndex={-1}
                  className={styles.step}
                  data-touch="primary"
                  aria-label={t("pos.closing.less", { denomination: label })}
                  disabled={count === 0}
                  onClick={() => setCount(row.id, count - 1)}
                >
                  <span aria-hidden="true">−</span>
                </button>
                <input
                  id={inputId}
                  type="text"
                  className={styles.count}
                  data-touch="primary"
                  inputMode={coarse ? "none" : "numeric"}
                  autoComplete="off"
                  readOnly={coarse}
                  value={count === 0 ? "" : String(count)}
                  placeholder="0"
                  onKeyDown={(event) => {
                    if (event.key === "Enter" && !event.nativeEvent.isComposing) {
                      event.preventDefault();
                      const next = DENOMINATIONS[index + 1];
                      const field = next && document.getElementById(`denomination-${next.id}`);
                      if (field) {
                        field.focus();
                      } else {
                        onEnter?.();
                      }
                    }
                  }}
                  onClick={
                    coarse
                      ? () => setPad({ id: row.id, value: count === 0 ? "" : String(count) })
                      : undefined
                  }
                  onChange={(event) => {
                    const parsed = parseCount(event.target.value);
                    if (parsed !== null && event.target.value.length <= MAX_DIGITS) {
                      setCount(row.id, parsed);
                    }
                  }}
                />
                <button
                  type="button"
                  tabIndex={-1}
                  className={styles.step}
                  data-touch="primary"
                  aria-label={t("pos.closing.more", { denomination: label })}
                  onClick={() => setCount(row.id, count + 1)}
                >
                  <span aria-hidden="true">+</span>
                </button>
                <span className={styles.subtotal}>
                  {formatEuro(subtotalCents(row.id, count) / 100)}
                </span>
              </div>
            );
          })}
        </div>
      ))}
      <NumberPad
        open={pad !== null}
        title={padLabel ? t(padLabel.labelKey) : t("pos.closing.count")}
        value={pad?.value ?? ""}
        onChange={(value) => setPad((current) => (current ? { ...current, value } : current))}
        onClose={closePad}
        integerOnly
      />
    </div>
  );
}
