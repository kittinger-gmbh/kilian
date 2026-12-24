import { useState } from "react";
import { Link } from "react-router";
import { t } from "../../../i18n/de";
import { formatDate } from "../../../components/formatStamp";
import styles from "../../../components/ListTable.module.css";
import { DefaultPrinterBadge, PrinterStatusBadge } from "../../printers/PrinterStatusBadge";
import { printerTypeText, showsDefaultMark } from "../../printers/printerTexts";
import type { Printer, PrinterStatus } from "../../printers/types";

/** The printer model as shown in the list ("LW450", "TSP143"). */
export function printerModelText(model: string): string {
  return model === "LW450" || model === "TSP143" ? t(`printers.model.${model}`) : model;
}

const DAY_MS = 24 * 60 * 60 * 1000;

/**
 * The certificate warning of a row: expired, or expiring within 30 days (ui-routes.md "Printer list" and "Expiry").
 * `null` when there is none or no certificate is stored.
 */
export function certificateWarning(
  notAfter: string | null | undefined,
  now: number,
): string | null {
  if (notAfter === null || notAfter === undefined) return null;
  const days = (new Date(notAfter).getTime() - now) / DAY_MS;
  if (days < 0) return t("printers.certificate.expired");
  if (days <= 30) return t("printers.certificate.expiring", { date: formatDate(notAfter) });
  return null;
}

/**
 * Rows of the admin list (ui-routes.md "Printer list"): Name (link to `/admin/drucker/{id}`), Modell, Typ, Status
 * (badge with its text) and Standard. One semantic table; below 768 px the same markup is stacked cards via CSS.
 */
export function PrinterList({ printers }: { printers: readonly Printer[] }) {
  // Judged against the time the list was shown (no clock read during render).
  const [now] = useState(() => Date.now());
  return (
    <table className={styles.table}>
      <caption className={styles.visuallyHidden}>{t("printers.title")}</caption>
      <thead>
        <tr>
          <th scope="col">{t("printers.list.column.name")}</th>
          <th scope="col">{t("printers.list.column.model")}</th>
          <th scope="col">{t("printers.list.column.type")}</th>
          <th scope="col">{t("printers.list.column.status")}</th>
          <th scope="col">{t("printers.list.column.default")}</th>
        </tr>
      </thead>
      <tbody>
        {printers.map((printer) => (
          <tr key={printer.id}>
            <th scope="row" className={styles.name}>
              <span className={styles.nameText}>
                <Link className={styles.nameLink} to={`/admin/drucker/${printer.id}`}>
                  {printer.name}
                </Link>
              </span>
            </th>
            <td data-label={t("printers.list.column.model")}>{printerModelText(printer.model)}</td>
            <td data-label={t("printers.list.column.type")}>{printerTypeText(printer.type)}</td>
            <td data-label={t("printers.list.column.status")}>
              <PrinterStatusBadge
                status={printer.status as PrinterStatus}
                statusMessage={printer.statusMessage}
                type={printer.type}
              />
              {certificateWarning(printer.certificateNotAfter, now) && (
                <p className={styles.warning}>
                  {certificateWarning(printer.certificateNotAfter, now)}
                </p>
              )}
            </td>
            <td data-label={t("printers.list.column.default")}>
              {showsDefaultMark(printer) && <DefaultPrinterBadge />}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
