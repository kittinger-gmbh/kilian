import { useId } from "react";
import { Link } from "react-router";
import { ViewState } from "../../components/ViewState";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { DefaultPrinterBadge, PrinterStatusBadge } from "../printers/PrinterStatusBadge";
import { printerTypeText, showsDefaultMark } from "../printers/printerTexts";
import type { PrinterStatus } from "../printers/types";
import { usePrinters } from "../printers/usePrinters";
import styles from "./PrinterCard.module.css";

/** The printers poll of the start page: every 15 s while the tab is visible (ui-routes.md "Start page card"). */
const POLL_MS = 15_000;

/**
 * The card "Drucker" at the bottom of the start page: one row per printer with the default mark and the status, each row
 * linking to `/drucker/:id`. Shown only to a person with `printers.view` (the start page checks it).
 */
export function PrinterCard() {
  const { hasPermission } = useSession();
  const { printers, loading } = usePrinters(POLL_MS);
  const headingId = useId();
  const canManage = hasPermission("printers.manage");

  return (
    <section className={styles.card} aria-labelledby={headingId}>
      <h2 id={headingId} className={styles.title}>
        {t("printers.start.title")}
      </h2>
      {loading ? (
        <ViewState kind="loading" />
      ) : printers.length === 0 ? (
        <p className={styles.empty}>
          {t("printers.start.empty")}{" "}
          {canManage && <Link to="/admin/drucker">{t("printers.start.setUp")}</Link>}
        </p>
      ) : (
        <ul className={styles.list}>
          {printers.map((printer) => (
            <li key={printer.id}>
              <Link className={styles.row} to={`/drucker/${encodeURIComponent(printer.id)}`}>
                <span className={styles.name}>{printer.name}</span>
                <span className={styles.type}>{printerTypeText(printer.type)}</span>
                {showsDefaultMark(printer) && <DefaultPrinterBadge />}
                <PrinterStatusBadge
                  status={printer.status as PrinterStatus}
                  statusMessage={printer.statusMessage}
                  type={printer.type}
                />
              </Link>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
