import { useState } from "react";
import { NumberPad } from "../../components/NumberPad";
import { TrashIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { formatEuro } from "../../lib/formatEuro";
import { formatQuantity } from "../../lib/formatQuantity";
import { lineTotalOf, type BasketAction, type BasketLine } from "./basketReducer";
import { lineAmountCents } from "./posMath";
import { LineDiscountDialog } from "./LineDiscountDialog";
import styles from "./BasketLines.module.css";

export interface BasketLinesProps {
  lines: BasketLine[];
  dispatch: (action: BasketAction) => void;
  /** The line that was just added or raised; it is highlighted briefly. */
  highlightId?: string | null;
  /** Called when a pad closes or a line was removed, so the page can return the focus to the scan field. */
  onDone?: () => void;
  /** The unit price of an entered price was tapped; the page shows the price dialog (FR-030). */
  onChangePrice?: (lineId: string) => void;
  /** A customer is linked: lines show their customer default or "kein Kundenrabatt" (ui-routes.md "Kassa"). */
  customerLinked?: boolean;
}

type Pad = { lineId: string } | null;

const euros = (cents: number) => formatEuro(cents / 100);

/** The basket lines of the sales screen (ui-routes.md "Basket line"). */
export function BasketLines({
  lines,
  dispatch,
  highlightId,
  onDone,
  onChangePrice,
  customerLinked = false,
}: BasketLinesProps) {
  const [pad, setPad] = useState<Pad>(null);
  const [value, setValue] = useState("");
  const [discountLineId, setDiscountLineId] = useState<string | null>(null);
  const discountLine = lines.find((line) => line.id === discountLineId) ?? null;

  const open = (lineId: string) => {
    setValue("");
    setPad({ lineId });
  };

  const close = () => {
    if (pad && value !== "") {
      dispatch({ type: "setCount", lineId: pad.lineId, text: value });
    }
    setPad(null);
    onDone?.();
  };

  const closeDiscount = () => {
    setDiscountLineId(null);
    onDone?.();
  };

  return (
    <>
      <ul className={styles.list}>
        {lines.map((line) => {
          const amount = lineAmountCents(line.countTenths, line.unitPriceCents);
          const total = lineTotalOf(line);
          const isReturn = line.countTenths < 0;
          const customerPercent =
            line.discount?.kind === "percent" && line.discount.source === "customer"
              ? line.discount.percent
              : null;
          return (
            <li
              key={line.id}
              className={styles.line}
              data-testid="basket-line"
              data-highlight={line.id === highlightId ? "" : undefined}
            >
              <div className={styles.info}>
                <span className={styles.name}>{line.name}</span>
                {line.priceEntered ? (
                  <span className={styles.unit}>
                    {t("pos.line.unit", {
                      count: formatQuantity(line.countTenths / 10),
                      price: "",
                    })}
                    <button
                      type="button"
                      tabIndex={0}
                      className={styles.price}
                      aria-label={t("pos.price.change", { price: euros(line.unitPriceCents) })}
                      onClick={() => onChangePrice?.(line.id)}
                    >
                      {euros(line.unitPriceCents)}
                    </button>
                  </span>
                ) : (
                  <span className={styles.unit}>
                    {t("pos.line.unit", {
                      count: formatQuantity(line.countTenths / 10),
                      price: euros(line.unitPriceCents),
                    })}
                  </span>
                )}
                {isReturn && <span className={styles.tag}>{t("pos.line.returnTag")}</span>}
                {customerLinked && customerPercent !== null && (
                  <span className={styles.discount}>
                    {t("pos.line.customerDiscount", {
                      percent: String(customerPercent).replace(".", ","),
                    })}
                  </span>
                )}
                {customerLinked && line.customerDiscountEligible === false && (
                  <span className={styles.unit}>{t("pos.line.noCustomerDiscount")}</span>
                )}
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
                  onClick={() => open(line.id)}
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
                  onClick={() => setDiscountLineId(line.id)}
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
        title={t("pos.line.countTitle")}
        value={value}
        onChange={setValue}
        onClose={close}
        allowNegative
        maxDecimals={1}
      />
      <LineDiscountDialog
        open={discountLine !== null}
        lineAmountCents={Math.abs(
          discountLine ? lineAmountCents(discountLine.countTenths, discountLine.unitPriceCents) : 0,
        )}
        discount={discountLine?.discount ?? null}
        onApply={(discount) => {
          if (discountLine) {
            dispatch({ type: "enterLineDiscount", lineId: discountLine.id, discount });
          }
          closeDiscount();
        }}
        onRemove={() => {
          if (discountLine) {
            dispatch({ type: "enterLineDiscount", lineId: discountLine.id, discount: null });
          }
          closeDiscount();
        }}
        onClose={closeDiscount}
      />
    </>
  );
}
