import { useEffect, useId, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { BackLink } from "../../components/BackLink";
import { DetailsPlaceholder, Fields } from "../../components/DetailsParts";
import { useDetails } from "../../components/useDetails";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import styles from "../admin/printers/PrinterDetailsPage.module.css";
import { DefaultPrinterBadge, PrinterStatusBadge } from "./PrinterStatusBadge";
import { PrinterQueue } from "./PrinterQueue";
import {
  formatReportedAt,
  printerStatusText,
  printerTypeText,
  showsDefaultMark,
} from "./printerTexts";
import type { PrinterDetails, PrinterStatus } from "./types";
import { usePrinterQueue } from "./usePrinterQueue";

/** The printer page reads and polls every 5 s while the tab is visible (ui-routes.md "Printer page"). */
const POLL_MS = 5000;

/** `/drucker/:id`: status and queue of one printer, for Users and Admins (`printers.view`). */
export function PrinterPage() {
  const { id = "" } = useParams();
  const { get } = usePrinterQueue();
  const { state, refresh, retry } = useDetails<PrinterDetails>(get, id);
  const { hasPermission } = useSession();
  const canClear = hasPermission("printers.queue.clear");
  const canManage = hasPermission("printers.manage");
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const headingId = useId();
  const statusId = useId();
  const queueId = useId();

  // Polls silently; the reference is kept so the interval starts once per page.
  const refreshRef = useRef(refresh);
  useEffect(() => {
    refreshRef.current = refresh;
  });
  useEffect(() => {
    const timer = setInterval(() => {
      if (document.visibilityState !== "hidden") refreshRef.current();
    }, POLL_MS);
    return () => clearInterval(timer);
  }, []);

  const name = state.status === "ready" ? state.details.name : null;
  useEffect(() => {
    if (name !== null) document.title = `${name} – KILIAN`;
  }, [name]);

  if (state.status !== "ready") {
    return (
      <DetailsPlaceholder
        state={state}
        fallback="/start"
        title={t("printers.title")}
        goneText={t("printers.gone")}
        onRetry={retry}
      />
    );
  }

  const printer = state.details;
  const reported = printer.statusReportedAt
    ? formatReportedAt(printer.statusReportedAt)
    : t("printers.details.neverReported");

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback="/start" />
      <div className={styles.titleRow}>
        <h1 id={headingId} className={styles.title}>
          <span>{printer.name}</span> {showsDefaultMark(printer) && <DefaultPrinterBadge />}{" "}
          <PrinterStatusBadge
            status={printer.status as PrinterStatus}
            statusMessage={printer.statusMessage}
            type={printer.type}
          />
        </h1>
        {canManage && (
          <div className={styles.actions}>
            <Link
              className={styles.secondary}
              to={`/admin/drucker/${encodeURIComponent(printer.id)}`}
            >
              {t("printers.action.manage")}
            </Link>
          </div>
        )}
      </div>

      <section className={styles.group} aria-labelledby={statusId}>
        <h2 id={statusId}>{t("printers.group.status")}</h2>
        <Fields
          items={[
            [t("printers.list.column.type"), printerTypeText(printer.type)],
            [
              t("printers.list.column.status"),
              printerStatusText({
                status: printer.status as PrinterStatus,
                statusMessage: printer.statusMessage,
                type: printer.type,
              }),
            ],
          ]}
        />
        <p>{t("printers.details.lastReported", { dateTime: reported })}</p>
      </section>

      <section className={styles.group} aria-labelledby={queueId}>
        <h2 id={queueId}>{t("printers.group.queue")}</h2>
        <PrinterQueue
          printer={printer}
          canClear={canClear}
          onMessage={setMessage}
          onChanged={() => refresh()}
        />
      </section>

      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
