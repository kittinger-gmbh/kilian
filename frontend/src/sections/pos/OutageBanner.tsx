import { AlertTriangleIcon } from "../../components/Icons";
import { formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import styles from "./OutageBanner.module.css";

export interface OutageBannerProps {
  kind: "deviceFailed" | "middlewareUnreachable";
  /** The start of the open outage (ISO time), shown as HH:mm. */
  since: string;
  /** "Nullbeleg erstellen (Ausfall beenden)": only a failed device ends with a null receipt. */
  onNullReceipt: () => void;
}

/**
 * The outage banner of the sales screen (ui-routes.md "Kassa: sales screen (changed)"): a warning above the basket with
 * the text of the outage kind. A failed device adds "Nullbeleg erstellen (Ausfall beenden)"; an unreachable fiskaltrust
 * cloud cashbox says that the receipts are signed again automatically.
 */
export function OutageBanner({ kind, since, onNullReceipt }: OutageBannerProps) {
  return (
    <div role="status" className={styles.banner}>
      <AlertTriangleIcon size={20} />
      <p>{t("pos.outage.banner", { time: formatTime(since) })}</p>
      {kind === "middlewareUnreachable" ? (
        <p className={styles.note}>{t("pos.outage.unreachableNote")}</p>
      ) : (
        <button type="button" tabIndex={0} className={styles.action} onClick={onNullReceipt}>
          {t("pos.outage.endWithNullReceipt")}
        </button>
      )}
    </div>
  );
}
