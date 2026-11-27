import { t } from "../../i18n/de";
import type { LabelPrintOutcome } from "./types";

const reasonKeys = {
  printerOffline: "labels.reason.printerOffline",
  notReached: "labels.reason.notReached",
  printerPaused: "labels.reason.printerPaused",
  paperOut: "labels.reason.paperOut",
  printerError: "labels.reason.printerError",
} as const;

/** The text for a failure reason; an unknown reason reads like a printer error. */
export function labelReasonText(reason: string): string {
  const key = Object.prototype.hasOwnProperty.call(reasonKeys, reason)
    ? reasonKeys[reason as keyof typeof reasonKeys]
    : reasonKeys.printerError;
  return t(key);
}

/** "Die Etiketten konnten nicht gedruckt werden: {reason}" */
export function labelFailureText(reason: string): string {
  return t("labels.failed", { reason: labelReasonText(reason) });
}

export function labelUnknownText(): string {
  return t("labels.unknown");
}

/** Network error or 5xx. */
export function labelNetworkErrorText(): string {
  return t("labels.error");
}

export function labelSuccessText(count: number, name: string): string {
  return t(count === 1 ? "labels.sent.one" : "labels.sent.other", { count, name });
}

/** "{n} Etiketten für „{article}“ auf „{printer}“ gedruckt." */
export function labelSentToText(count: number, name: string, printer: string): string {
  return t(count === 1 ? "labels.sentTo.one" : "labels.sentTo.other", { count, name, printer });
}

/** "{n} Etiketten für {m} Artikel auf „{printer}“ gedruckt." */
export function labelBulkSentToText(labels: number, articles: number, printer: string): string {
  return t("labels.bulk.sentTo", { labels, articles, printer });
}

/** `unknown` outcome with the printer name. */
export function labelUnknownOnText(printer: string): string {
  return t("labels.printer.unknown", { printer });
}

const printerStatusKeys = {
  switchedOff: "labels.printer.switchedOff",
  paused: "labels.printer.paused",
  noLabels: "labels.printer.noLabels",
  error: "labels.printer.error",
  notConnected: "labels.printer.notConnected",
} as const;

/** The error text of `printerUnavailable`; a status without its own text (or none) reads "nicht verbunden". */
export function labelPrinterUnavailableText(printer: string, status?: string): string {
  const key =
    status !== undefined && Object.prototype.hasOwnProperty.call(printerStatusKeys, status)
      ? printerStatusKeys[status as keyof typeof printerStatusKeys]
      : printerStatusKeys.notConnected;
  return t(key, { printer });
}

/** "„{printer}“ gibt es nicht mehr." (`printerNotFound`, also `notLabelPrinter`: the list never offers other types). */
export function labelPrinterGoneText(printer: string): string {
  return t("labels.printer.gone", { printer });
}

/**
 * The error text of a refused or unclear print that names the printer; `null` for outcomes that do not (the caller shows its own).
 */
export function labelPrinterOutcomeText(
  outcome: LabelPrintOutcome,
  printer: string,
): string | null {
  switch (outcome.status) {
    case "unknown":
      return labelUnknownOnText(printer);
    case "printerNotFound":
    case "notLabelPrinter":
      return labelPrinterGoneText(printer);
    case "printerUnavailable":
      return labelPrinterUnavailableText(printer, outcome.printerStatus);
    default:
      return null;
  }
}
