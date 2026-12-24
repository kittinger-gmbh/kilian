import { useState } from "react";
import { t, type MessageKey } from "../../i18n/de";
import styles from "../../components/ListTable.module.css";
import type { StatusMessage } from "../../components/StatusBar";
import { ViewState } from "../../components/ViewState";
import { formatDate } from "../../components/formatStamp";
import { ClearQueueDialog } from "./ClearQueueDialog";
import type { PrinterDetails, QueueEntry } from "./types";
import queueStyles from "./PrinterQueue.module.css";

const pad = (n: number) => String(n).padStart(2, "0");

/** `HH:mm:ss`, with the date in front when the entry was handed over on another day. */
export function formatQueueTime(iso: string, now = new Date()): string {
  const d = new Date(iso);
  const clock = `${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
  const sameDay =
    d.getFullYear() === now.getFullYear() &&
    d.getMonth() === now.getMonth() &&
    d.getDate() === now.getDate();
  return sameDay ? clock : `${formatDate(iso)} ${clock}`;
}

const STATE_KEYS: Record<string, MessageKey> = {
  waiting: "printers.queue.state.waiting",
  printing: "printers.queue.state.printing",
  error: "printers.queue.state.error",
};

function stateText(state: QueueEntry["state"]): string {
  return t(STATE_KEYS[state] ?? "printers.queue.state.waiting");
}

export interface PrinterQueueProps {
  /** The printer as the page read it (queue, `queueMore`, `available`). */
  printer: PrinterDetails;
  /** Whether the User may clear the queue (`printers.queue.clear`). */
  canClear: boolean;
  /** The result of a clear, for the status bar of the page. */
  onMessage: (message: StatusMessage) => void;
  /** After a clear: the page reads the printer again. */
  onChanged: () => void;
}

/**
 * The queue of one printer (ui-routes.md "Queue"): the table of the entries, "und {n} weitere Aufträge", the empty and the
 * unavailable texts, and "Warteschlange leeren" with its confirm.
 */
export function PrinterQueue({ printer, canClear, onMessage, onChanged }: PrinterQueueProps) {
  const [clearing, setClearing] = useState(false);
  const queue = printer.queue ?? [];
  const more = Number(printer.queueMore ?? 0);
  const empty = queue.length === 0 && more === 0;
  const unavailable = !printer.available;
  const clearDisabled = !canClear || unavailable || empty;

  return (
    <div className={queueStyles.queue}>
      {unavailable ? (
        <ViewState kind="empty" text={t("printers.queue.unavailable")} />
      ) : empty ? (
        <ViewState kind="empty" text={t("printers.queue.empty")} />
      ) : (
        <>
          <table className={styles.table}>
            <caption className={styles.visuallyHidden}>{t("printers.group.queue")}</caption>
            <thead>
              <tr>
                <th scope="col">{t("printers.queue.column.time")}</th>
                <th scope="col">
                  {t(
                    printer.type === "receipt"
                      ? "printers.queue.column.receipt"
                      : "printers.queue.column.labels",
                  )}
                </th>
                <th scope="col">{t("printers.queue.column.state")}</th>
              </tr>
            </thead>
            <tbody>
              {queue.map((entry, index) => (
                <tr key={`${entry.handedOverAt}-${index}`}>
                  <td data-label={t("printers.queue.column.time")}>
                    {formatQueueTime(entry.handedOverAt)}
                  </td>
                  <td
                    data-label={t(
                      printer.type === "receipt"
                        ? "printers.queue.column.receipt"
                        : "printers.queue.column.labels",
                    )}
                  >
                    {entry.receipt ? entry.receipt : Number(entry.labelCount)}
                  </td>
                  <td data-label={t("printers.queue.column.state")}>{stateText(entry.state)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {more > 0 && (
            <p className={queueStyles.note}>{t("printers.queue.more", { count: more })}</p>
          )}
        </>
      )}
      {canClear && (
        <div className={queueStyles.actions}>
          <button
            tabIndex={0}
            type="button"
            className={queueStyles.clear}
            disabled={clearDisabled}
            onClick={() => setClearing(true)}
          >
            {t("printers.queue.clear")}
          </button>
        </div>
      )}
      <ClearQueueDialog
        open={clearing}
        printer={printer}
        onCancel={() => setClearing(false)}
        onDone={(message) => {
          setClearing(false);
          onMessage(message);
          onChanged();
        }}
      />
    </div>
  );
}
