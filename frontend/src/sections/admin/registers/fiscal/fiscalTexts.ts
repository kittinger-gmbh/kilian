import { t, type MessageKey } from "../../../../i18n/de";
import { formatDate, formatTime } from "../../../../components/formatStamp";
import type { Stamp } from "../../../../components/HistoryList";
import type { ReceiptPrintResult, RegisterFiscal } from "./useRegisterFiscal";

/** `dd.MM.yyyy HH:mm`, the time the status line and the warnings show. */
export const stampTime = (iso: string) => `${formatDate(iso)} ${formatTime(iso)}`;

/** "Erledigt am {Datum} von {Name}" for a step stamp. */
export const doneText = (stamp: Stamp) =>
  t("fiscal.setup.done", { date: formatDate(stamp.at), name: stamp.by ?? "" });

/** The stamp of the start receipt check: the step stamp, else the check on the receipt itself. */
export function startReceiptChecked(fiscal: RegisterFiscal): Stamp | null {
  return fiscal.steps.startReceiptChecked ?? fiscal.startReceipt?.checked ?? null;
}

export type FiscalTone = "ready" | "warning" | "neutral";

/** The status line of the tab (FR-006): its text and tone; an open outage wins over the operating states. */
export function fiscalStatus(fiscal: RegisterFiscal): { text: string; tone: FiscalTone } {
  if (fiscal.status === "stopped") {
    return { text: t("fiscal.status.retired"), tone: "neutral" };
  }
  if (fiscal.status === "notFiscalized") {
    return { text: t("fiscal.status.notFiscalized"), tone: "neutral" };
  }
  if (fiscal.status === "connected") {
    return { text: t("fiscal.status.connected"), tone: "warning" };
  }
  const open = fiscal.outages.find((outage) => !outage.endedAt);
  if (open) {
    return {
      text: t("fiscal.status.outage", { time: stampTime(open.startedAt) }),
      tone: "warning",
    };
  }
  return startReceiptChecked(fiscal)
    ? { text: t("fiscal.status.inOperation"), tone: "ready" }
    : { text: t("fiscal.status.inOperationCheck"), tone: "warning" };
}

const REFUSALS: Readonly<Record<string, MessageKey>> = {
  queueUnknown: "fiscal.refusal.queueUnknown",
  middlewareNotSetUp: "fiscal.refusal.middlewareNotSetUp",
  middlewareNotConnected: "fiscal.refusal.middlewareNotConnected",
  missingRksvCategory: "fiscal.refusal.missingRksvCategory",
  scuStepMissing: "fiscal.refusal.scuStepMissing",
  startReceiptExists: "fiscal.refusal.startReceiptExists",
  startReceiptMissing: "fiscal.refusal.startReceiptMissing",
  notFiscalized: "fiscal.refusal.notFiscalized",
  noReceiptPrinter: "fiscal.refusal.noReceiptPrinter",
  companyProfileIncomplete: "fiscal.refusal.companyProfileIncomplete",
  cardPaymentRunning: "fiscal.refusal.cardPaymentRunning",
  dayOpen: "fiscal.refusal.dayOpen",
  confirmationMismatch: "fiscal.refusal.confirmationMismatch",
  exportRange: "fiscal.refusal.exportRange",
  exportNotReady: "fiscal.refusal.exportNotReady",
};

/** The German text of a refusal code of the tab; `register` names the other register of `queueInUse`. */
export function refusalText(code: string, register?: string): string {
  if (code === "queueInUse") {
    return t("fiscal.refusal.queueInUse", { name: register ?? "" });
  }
  return t(REFUSALS[code] ?? "fiscal.actionFailed");
}

/** The text of a finished print of a special receipt (`sent` is shown as printed). */
export function printOutcome(
  result: Pick<ReceiptPrintResult, "outcome" | "reason">,
  receiptNumber: string,
  kind: "start" | "null" | "stop" = "start",
): { tone: "success" | "error"; text: string } {
  if (result.outcome === "sent") {
    const key =
      kind === "null"
        ? "pos.nullReceipt.done"
        : kind === "stop"
          ? "fiscal.retire.done"
          : "fiscal.setup.startReceipt.printed";
    return { tone: "success", text: t(key, { number: receiptNumber }) };
  }
  if (result.outcome === "failed") {
    return {
      tone: "error",
      text: t(
        result.reason === "paperOut" ? "receipts.print.paperOut" : "receipts.print.printerOffline",
      ),
    };
  }
  return { tone: "error", text: t("receipts.print.unknown") };
}
