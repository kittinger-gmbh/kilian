import { Badge } from "../../components/Badge";
import { t } from "../../i18n/de";
import { printerStatusText, printerStatusTone } from "./printerTexts";
import type { PrinterStatus } from "./types";

/** The status of a printer as a badge with its text, e.g. "Bereit" (ui-routes.md "Status texts and badges"). */
export function PrinterStatusBadge({
  status,
  statusMessage,
  className,
}: {
  status: PrinterStatus;
  statusMessage?: string | null;
  className?: string;
}) {
  return (
    <Badge tone={printerStatusTone(status)} className={className}>
      {printerStatusText({ status, statusMessage })}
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
