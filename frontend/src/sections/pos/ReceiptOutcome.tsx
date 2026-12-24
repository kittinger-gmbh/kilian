import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import type { ReceiptPrintState } from "./useReceiptPrint";
import styles from "./ReceiptOutcome.module.css";

/**
 * The status bar message of a receipt print: "… Beleg wird gedruckt …" while it runs, then the outcome. An outcome that
 * can be repeated carries the text action "Beleg drucken". Null when nothing is followed.
 */
export function receiptStatusMessage(
  state: ReceiptPrintState | null,
  onPrint: (transactionId: string) => void,
): StatusMessage | null {
  if (state === null) return null;
  if (state.phase === "printing") {
    const text = t("receipts.print.printing");
    return { tone: "success", text: state.lead ? `${state.lead} ${text}` : text };
  }
  return {
    tone: state.tone,
    text: (
      <>
        {state.text}
        {state.retry && (
          <>
            {" "}
            <button
              type="button"
              tabIndex={0}
              className={styles.action}
              onClick={() => onPrint(state.transactionId)}
            >
              {t("receipts.print.action")}
            </button>
          </>
        )}
      </>
    ),
  };
}

/**
 * The status bar message of the day report's print (`dayReportOutcome`): `lead` is the closing's text before it; a failed
 * print carries the text action "Tagesbericht drucken".
 */
export function dayReportStatusMessage(
  outcome: { tone: "success" | "error"; text: string; retry: boolean },
  onPrint: () => void,
  lead?: string,
): StatusMessage {
  return {
    tone: outcome.tone,
    text: (
      <>
        {lead ? `${lead} ` : ""}
        {outcome.text}
        {outcome.retry && (
          <>
            {" "}
            <button type="button" tabIndex={0} className={styles.action} onClick={onPrint}>
              {t("pos.closing.printReport")}
            </button>
          </>
        )}
      </>
    ),
  };
}
