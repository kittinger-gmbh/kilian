import { useState } from "react";
import { NumberPad } from "../../components/NumberPad";
import { TrashIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { formatEuro } from "../articles/formatEuro";
import { formatQuantity } from "../stock/formatQuantity";
import { lineTotalOf, type BasketAction, type BasketLine } from "./basketReducer";
import { lineAmountCents } from "./posMath";
import styles from "./BasketLines.module.css";

export interface BasketLinesProps {
  lines: BasketLine[];
  dispatch: (action: BasketAction) => void;
  /** The line that was just added or raised; it is highlighted briefly. */
  highlightId?: string | null;
  /** Called when a pad closes or a line was removed, so the page can return the focus to the scan field. */
  onDone?: () => void;
}

type Pad = { lineId: string; kind: "count" | "discount" } | null;

const euros = (cents: number) => formatEuro(cents / 100);

/** Parses a typed euro amount ("2,5", "2.50") into cents; null when empty or invalid. */
function parseCents(text: string): number | null {
  const match = /^(\d+)(?:[.,](\d{1,2}))?$/.exec(text.trim());
  if (!match) {
    return null;
  }
  return Number(match[1]) * 100 + Number((match[2] ?? "").padEnd(2, "0"));
}

/** The basket lines of the sales screen (ui-routes.md "Basket line"). */
export function BasketLines({ lines, dispatch, highlightId, onDone }: BasketLinesProps) {
  const [pad, setPad] = useState<Pad>(null);
  const [value, setValue] = useState("");
  const [error, setError] = useState<string | null>(null);

  const open = (lineId: string, kind: "count" | "discount") => {
    setValue("");
    setError(null);
    setPad({ lineId, kind });
  };

  const close = () => {
    // A second close (Escape) after the message dismisses the pad without applying the rejected value.
    if (pad && value !== "" && error === null) {
      if (pad.kind === "count") {
        dispatch({ type: "setCount", lineId: pad.lineId, text: value });
      } else {
        const cents = parseCents(value);
        const line = lines.find((item) => item.id === pad.lineId);
        if (
          cents !== null &&
          line &&
          cents > Math.abs(lineAmountCents(line.countTenths, line.unitPriceCents))
        ) {
          // exceedsLine: the message is shown and the pad stays open for a correction.
          setError(t("pos.line.discountExceeds"));
          return;
        }
        if (cents !== null) {
          // 0 removes the discount.
          dispatch({
            type: "setLineDiscount",
            lineId: pad.lineId,
            cents: cents === 0 ? null : cents,
          });
        }
      }
    }
    setError(null);
    setPad(null);
    onDone?.();
  };

  return (
    <>
      <ul className={styles.list}>
        {lines.map((line) => {
          const amount = lineAmountCents(line.countTenths, line.unitPriceCents);
          const total = lineTotalOf(line);
          const isReturn = line.countTenths < 0;
          return (
            <li
              key={line.id}
              className={styles.line}
              data-testid="basket-line"
              data-highlight={line.id === highlightId ? "" : undefined}
            >
              <div className={styles.info}>
                <span className={styles.name}>{line.name}</span>
                <span className={styles.unit}>
                  {t("pos.line.unit", {
                    count: formatQuantity(line.countTenths / 10),
                    price: euros(line.unitPriceCents),
                  })}
                </span>
                {isReturn && <span className={styles.tag}>{t("pos.line.returnTag")}</span>}
              </div>
              <div className={styles.amounts}>
                {line.lineDiscountCents > 0 && (
                  <>
                    <s className={styles.struck}>{euros(amount)}</s>
                    <span className={styles.discount}>
                      {t("pos.line.discountAmount", { amount: euros(line.lineDiscountCents) })}
                    </span>
                  </>
                )}
                <span className={styles.total}>{euros(total)}</span>
              </div>
              <div className={styles.controls}>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.step}
                  data-touch="primary"
                  aria-label={t("pos.line.lessLabel", { name: line.name })}
                  onClick={() => dispatch({ type: "step", lineId: line.id, delta: -1 })}
                >
                  <span aria-hidden="true">−</span>
                </button>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.count}
                  data-touch="primary"
                  aria-label={t("pos.line.countButton", {
                    name: line.name,
                    count: formatQuantity(line.countTenths / 10),
                  })}
                  onClick={() => open(line.id, "count")}
                >
                  {formatQuantity(line.countTenths / 10)}
                </button>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.step}
                  data-touch="primary"
                  aria-label={t("pos.line.moreLabel", { name: line.name })}
                  onClick={() => dispatch({ type: "step", lineId: line.id, delta: 1 })}
                >
                  <span aria-hidden="true">+</span>
                </button>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.discountButton}
                  data-touch="primary"
                  aria-label={t("pos.line.discountLabel", { name: line.name })}
                  onClick={() => open(line.id, "discount")}
                >
                  {t("pos.line.discount")}
                </button>
                <button
                  type="button"
                  tabIndex={0}
                  className={styles.remove}
                  aria-label={t("pos.line.removeLabel", { name: line.name })}
                  title={t("pos.line.remove")}
                  onClick={() => {
                    dispatch({ type: "remove", lineId: line.id });
                    onDone?.();
                  }}
                >
                  <TrashIcon />
                </button>
              </div>
            </li>
          );
        })}
      </ul>
      <NumberPad
        open={pad !== null}
        title={pad?.kind === "discount" ? t("pos.line.discountTitle") : t("pos.line.countTitle")}
        value={value}
        onChange={(next) => {
          setError(null);
          setValue(next);
        }}
        onClose={close}
        error={error}
        allowNegative={pad?.kind === "count"}
        maxDecimals={pad?.kind === "count" ? 1 : 2}
      />
    </>
  );
}
