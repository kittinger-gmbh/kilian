import { useState } from "react";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { formatQuantity } from "../../lib/formatQuantity";
import {
  labelFailureText,
  labelNetworkErrorText,
  labelSuccessText,
  labelUnknownText,
} from "../labels/labelTexts";
import { readAnyPrintDialog } from "../labels/printDialogRestore";
import { useLabelPrint } from "../labels/useLabelPrint";
import { usePrintAvailability } from "../printers/usePrintAvailability";
import type { EditorLine } from "./movementDocument";

/** The most labels one print request may carry. */
const MAX_LABELS = 50;

/** What the quantity dialog of a line starts with. */
export interface PrintDialog {
  articleId: string;
  prefill: number;
  hint?: string;
  limitMessage?: string;
}

/**
 * The label printing of the lines of a delivery: the quantity dialog (also opened again after the printer page), the quick print
 * of a whole line total, and which line is printing.
 */
export function useLinePrint(
  lines: readonly EditorLine[],
  onPrintMessage: ((message: StatusMessage) => void) | undefined,
) {
  const { print } = useLabelPrint();
  const availability = usePrintAvailability();
  // A line's quantity dialog left for the printer page is opened again on return (printDialogRestore.ts).
  const [restoredLine] = useState(() => {
    const entry = readAnyPrintDialog("article");
    return entry && lines.some((line) => line.article?.id === entry.target) ? entry : null;
  });
  const [dialog, setDialog] = useState<PrintDialog | null>(() =>
    restoredLine ? { articleId: restoredLine.target, prefill: 1 } : null,
  );
  const [printingLine, setPrintingLine] = useState<string | null>(null);

  /** Prints the whole line total at once (1-50, whole), or opens the dialog with the rounded-up total. */
  const printTotal = async (line: EditorLine, total: number) => {
    const article = line.article;
    if (!article || !onPrintMessage) return;
    const count = Math.ceil(total);
    if (!Number.isInteger(total) || count > MAX_LABELS) {
      setDialog({
        articleId: article.id,
        prefill: count,
        ...(Number.isInteger(total)
          ? { limitMessage: t("labels.dialog.error.limit") }
          : { hint: t("labels.dialog.rounded", { total: formatQuantity(total), count }) }),
      });
      return;
    }
    // The quick print goes to the default printer of the last poll (ui-routes "Print actions (changed)").
    const printer = availability.defaultPrinter;
    if (!printer) return;
    setPrintingLine(line.id);
    const name = line.articleName;
    const failed = (text: string): StatusMessage => ({
      tone: "error",
      text: t("labels.line.failed", { name, text }),
    });
    try {
      const outcome = await print([{ articleId: article.id, count }], printer.id);
      if (!outcome) return;
      switch (outcome.status) {
        case "sent":
          onPrintMessage({ tone: "success", text: labelSuccessText(count, name) });
          break;
        case "failed":
          onPrintMessage(failed(labelFailureText(outcome.reason)));
          break;
        case "unknown":
          onPrintMessage(failed(labelUnknownText()));
          break;
        case "noEan":
          onPrintMessage(failed(t("labels.line.noEan")));
          break;
        case "priceTooHigh":
          onPrintMessage(failed(t("labels.priceTooHigh")));
          break;
        default:
          onPrintMessage(failed(labelNetworkErrorText()));
      }
    } finally {
      setPrintingLine(null);
    }
  };

  return { availability, restoredLine, dialog, setDialog, printingLine, printTotal };
}
