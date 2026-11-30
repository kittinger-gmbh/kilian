import type { MessageKey } from "../../i18n/de";
import { t } from "../../i18n/de";
import type { BadgeTone } from "../../components/Badge";
import type { PrinterStatus } from "./types";

// Status texts and badge tones of specs/011-printer-selection/contracts/ui-routes.md, "Status texts and badges".
// The text is always shown; the tone only repeats it.

const STATUS_KEYS: Record<PrinterStatus, MessageKey> = {
  ready: "printers.status.ready",
  paused: "printers.status.paused",
  noLabels: "printers.status.noLabels",
  error: "printers.status.error",
  switchedOff: "printers.status.switchedOff",
  notConnected: "printers.status.notConnected",
  notSetUp: "printers.status.notSetUp",
};

const SHORT_KEYS: Record<PrinterStatus, MessageKey> = {
  ready: "printers.statusShort.ready",
  paused: "printers.statusShort.paused",
  noLabels: "printers.statusShort.noLabels",
  error: "printers.statusShort.error",
  switchedOff: "printers.statusShort.switchedOff",
  notConnected: "printers.statusShort.notConnected",
  notSetUp: "printers.statusShort.notSetUp",
};

const TONES: Record<PrinterStatus, BadgeTone> = {
  ready: "success",
  paused: "warning",
  noLabels: "warning",
  error: "danger",
  switchedOff: "danger",
  notConnected: "neutral",
  notSetUp: "neutral",
};

/** The status text, e.g. "Bereit" or "Fehler – {statusMessage}" (a bare "Fehler" without a message). */
export function printerStatusText(printer: {
  status: PrinterStatus;
  statusMessage?: string | null;
}): string {
  if (printer.status === "error") {
    return printer.statusMessage
      ? t("printers.status.error", { statusMessage: printer.statusMessage })
      : t("printers.status.errorBare");
  }
  return t(STATUS_KEYS[printer.status]);
}

/** The lower-case form used inside sentences, e.g. "nicht verbunden" in "Standarddrucker „Laden“ nicht verbunden.". */
export function printerStatusShortText(status: PrinterStatus): string {
  return t(SHORT_KEYS[status]);
}

/** The badge tone of a status (ui-routes.md "Badge meaning"). */
export function printerStatusTone(status: PrinterStatus): BadgeTone {
  return TONES[status];
}

const pad = (n: number) => String(n).padStart(2, "0");

/** `dd.MM.yyyy HH:mm:ss` in the browser's time zone (the "Zuletzt gemeldet" stamp, ui-routes.md "Admin details page"). */
export function formatReportedAt(iso: string): string {
  const d = new Date(iso);
  const day = `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()}`;
  return `${day} ${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
}
