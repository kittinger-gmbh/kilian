import { t } from "../../i18n/de";
import styles from "./PaymentStep.module.css";

/** An amount of the payment step: its label and the entered value (empty until one is entered); a tap opens the pad. */
export function AmountButton({
  label,
  valueText,
  onClick,
}: {
  label: string;
  valueText: string;
  onClick: () => void;
}) {
  return (
    <div className={styles.given}>
      <button type="button" tabIndex={0} className={styles.givenButton} onClick={onClick}>
        <span>{label}</span>
        <span className={styles.givenValue}>{valueText}</span>
      </button>
    </div>
  );
}

/** The quick amounts under an amount: the exact amount first, then the rounded ones. */
export function QuickAmounts({
  cents,
  selectedCents,
  onSelect,
}: {
  cents: number[];
  selectedCents: number | null;
  onSelect: (cents: number) => void;
}) {
  return (
    <div className={styles.quick}>
      {cents.map((value, index) => (
        <button
          key={value}
          type="button"
          tabIndex={0}
          className={styles.quickButton}
          data-touch="primary"
          aria-pressed={selectedCents === value}
          onClick={() => onSelect(value)}
        >
          {index === 0 ? t("pos.pay.exact") : t("pos.pay.quick", { amount: value / 100 })}
        </button>
      ))}
    </div>
  );
}
