import { RowActionButton } from "../../components/RowActionButton";
import { PrinterIcon, PrinterStackIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import type { ReceiptPrintSummary } from "./types";

/**
 * The quiet icon button of a receipt row (design system, row tools): the printer for the original while none was printed,
 * the printer stack for a copy ("Belegkopie {Nr} drucken"). The server decides original or copy when it prints (FR-023);
 * the icon only announces it. Used by the day review and the table "Sonderbelege".
 */
export function ReceiptPrintButton({
  number,
  print,
  onPrint,
}: {
  /** The transaction's number as the row shows it. */
  number: number | string;
  print: ReceiptPrintSummary;
  onPrint: () => void;
}) {
  const copy = print.status === "printed";
  return (
    <RowActionButton
      label={t(copy ? "receipts.print.rowCopy" : "receipts.print.rowOriginal", {
        number: String(number),
      })}
      tone="info"
      icon={copy ? <PrinterStackIcon size={20} /> : <PrinterIcon size={20} />}
      onClick={onPrint}
    />
  );
}
