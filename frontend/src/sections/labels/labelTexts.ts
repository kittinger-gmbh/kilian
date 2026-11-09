import { t } from "../../i18n/de";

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
