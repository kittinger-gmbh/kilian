import { t } from "../../../../i18n/de";
import { AlertCircleIcon, AlertTriangleIcon, CheckCircleIcon } from "../../../../components/Icons";
import { fiscalStatus } from "./fiscalTexts";
import type { RegisterFiscal } from "./useRegisterFiscal";
import styles from "./FiscalTab.module.css";

/** A value with its "Kopieren" action; the accessible name names the value ("Kassen-ID kopieren"). */
export function CopyValue({
  label,
  value,
  onCopy,
}: {
  label: string;
  value: string;
  onCopy: (value: string) => void;
}) {
  return (
    <button
      tabIndex={0}
      type="button"
      className={styles.secondary}
      aria-label={t("fiscal.copyValue", { label })}
      onClick={() => onCopy(value)}
    >
      {t("fiscal.copy")}
    </button>
  );
}

/**
 * The top of the tab: the status as icon and text (never colour alone, FR-050), the Kassen-ID with "Kopieren" and
 * "Offene Signaturen: {n}" when n > 0.
 */
export function FiscalStatusLine({
  fiscal,
  onCopy,
}: {
  fiscal: RegisterFiscal;
  onCopy: (value: string) => void;
}) {
  const { text, tone } = fiscalStatus(fiscal);
  const Icon =
    tone === "ready" ? CheckCircleIcon : tone === "warning" ? AlertTriangleIcon : AlertCircleIcon;
  const pending = Number(fiscal.pendingCount);
  return (
    <div className={styles.top}>
      <p className={`${styles.status} ${styles[tone]}`} data-testid="fiscal-status">
        <Icon size={22} />
        <span>{text}</span>
      </p>
      {fiscal.cashBoxIdentification && (
        <p className={styles.valueLine}>
          <span>{`${t("fiscal.kassenId")}: ${fiscal.cashBoxIdentification}`}</span>
          <CopyValue
            label={t("fiscal.kassenId")}
            value={fiscal.cashBoxIdentification}
            onCopy={onCopy}
          />
        </p>
      )}
      {pending > 0 && <p>{t("fiscal.openSignatures", { count: pending })}</p>}
    </div>
  );
}
