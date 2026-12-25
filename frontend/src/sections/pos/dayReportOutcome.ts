import { t } from "../../i18n/de";
import type { PrintOutcome } from "./types";

/** The reasons of a failed print of the day report as the end of "Der Tagesbericht wurde nicht gedruckt: …". */
function reasonText(reason: string | null | undefined): string {
  switch (reason) {
    case "paperOut":
      return t("pos.closing.report.reason.paperOut");
    case "noReceiptPrinter":
      return t("pos.closing.report.reason.noReceiptPrinter");
    default:
      // printerUnavailable, printerOffline, printerPaused, printerError, expired and anything unknown
      return t("pos.closing.report.reason.printerOffline");
  }
}

/**
 * The text of the day report's print: "Tagesbericht gedruckt." or "Der Tagesbericht wurde nicht gedruckt: {Grund}.".
 * `retry` says that "Tagesbericht drucken" is offered with it. An outcome that is still open or unknown is unclear.
 */
export function dayReportOutcome(outcome: PrintOutcome): {
  tone: "success" | "error";
  text: string;
  retry: boolean;
} {
  if (outcome.outcome === "sent") {
    return { tone: "success", text: t("pos.closing.report.printed"), retry: false };
  }
  if (outcome.outcome === "failed") {
    return {
      tone: "error",
      text: t("pos.closing.report.failed", { reason: reasonText(outcome.reason) }),
      retry: true,
    };
  }
  return { tone: "error", text: t("pos.closing.report.unknown"), retry: true };
}
