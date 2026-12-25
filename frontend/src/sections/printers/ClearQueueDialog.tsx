import { t } from "../../i18n/de";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import type { StatusMessage } from "../../components/StatusBar";
import { usePrinterQueue, type QueueClearOutcome } from "./usePrinterQueue";
import type { PrinterDetails } from "./types";

export interface ClearQueueDialogProps {
  open: boolean;
  printer: PrinterDetails;
  onCancel: () => void;
  /** The result for the status bar; the caller closes the dialog. */
  onDone: (message: StatusMessage) => void;
}

/** The status bar text of a clear (ui-routes.md "Queue", results). */
export function clearOutcomeMessage(outcome: QueueClearOutcome): StatusMessage {
  switch (outcome.kind) {
    case "done":
      return {
        tone: "success",
        text:
          outcome.removedJobs === 1
            ? t("printers.queue.clear.done.one")
            : t("printers.queue.clear.done", { count: outcome.removedJobs }),
      };
    case "unknown":
      return { tone: "warning", text: t("printers.queue.clear.unknown") };
    case "notConnected":
      return { tone: "error", text: t("printers.queue.clear.notConnected") };
    case "gone":
      return { tone: "error", text: t("printers.gone") };
    case "failed":
    case "error":
      return { tone: "error", text: t("printers.queue.clear.failed") };
  }
}

/** The confirm "Warteschlange leeren?" with the number of jobs and labels that are removed (ui-routes.md "Queue"). */
export function ClearQueueDialog({ open, printer, onCancel, onDone }: ClearQueueDialogProps) {
  const { clearQueue } = usePrinterQueue();
  const queue = printer.queue ?? [];
  const jobs = queue.length + Number(printer.queueMore ?? 0);
  const labels = queue.reduce((sum, entry) => sum + Number(entry.labelCount), 0);
  // A receipt printer's jobs are receipts, not labels (feature 012).
  const body =
    printer.type === "receipt"
      ? t("printers.queue.clear.bodyReceipt", { count: jobs, name: printer.name })
      : t("printers.queue.clear.body", { count: jobs, labels, name: printer.name });

  return (
    <ConfirmDialog
      open={open}
      title={t("printers.queue.clear.title")}
      body={body}
      confirmLabel={t("printers.queue.clear.confirm")}
      tone="danger"
      onCancel={onCancel}
      onConfirm={async () => {
        const outcome = await clearQueue(printer.id);
        onDone(clearOutcomeMessage(outcome));
        return false;
      }}
    />
  );
}
