import { Badge } from "../../components/Badge";
import { t } from "../../i18n/de";
import { printerStatusText, printerStatusTone } from "./printerTexts";
import type { PrinterStatus, PrinterType } from "./types";

/** The status of a printer as a badge with its text, e.g. "Bereit" (ui-routes.md "Status texts and badges"). */
export function PrinterStatusBadge({
  status,
  statusMessage,
  type,
  className,
}: {
  status: PrinterStatus;
  statusMessage?: string | null;
  /** A receipt printer reads "Kein Papier" when it has no paper (feature 012). */
  type?: PrinterType;
  className?: string;
}) {
  return (
    <Badge tone={printerStatusTone(status)} className={className}>
      {printerStatusText({ status, statusMessage, type })}
    </Badge>
  );
}

/** The text mark "Standarddrucker" of the default printer. */
export function DefaultPrinterBadge({ className }: { className?: string }) {
  return (
    <Badge tone="neutral" className={className}>
      {t("printers.badge.default")}
    </Badge>
  );
}
