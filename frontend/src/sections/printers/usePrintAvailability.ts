import { useMemo } from "react";
import { t } from "../../i18n/de";
import type { Printer, PrinterStatus } from "./types";
import { printerStatusShortText } from "./printerTexts";
import { usePrinters } from "./usePrinters";

/** The print actions poll the printers every 30 s while the tab is visible (ui-routes.md "Print actions (changed)"). */
const POLL_MS = 30_000;

export interface PrintAvailability {
  /** At least one label printer is set up. */
  hasLabelPrinter: boolean;
  /** At least one label printer can take a job now (FR-020a). */
  anyAvailable: boolean;
  /** The default label printer, from the last poll. */
  defaultPrinter: Printer | undefined;
  /** The default printer can take a job now. */
  defaultAvailable: boolean;
  /**
   * The hint of every print action while none can print: "Kein Etikettendrucker eingerichtet." or
   * "Kein Etikettendrucker verbunden.". `null` while printers load or when one is available.
   */
  hint: string | null;
  /**
   * The hint of the quick print while the default is unavailable (e.g. "Standarddrucker „Laden“ nicht verbunden.");
   * `null` otherwise.
   */
  defaultHint: string | null;
  /** No answer yet. */
  loading: boolean;
}

/**
 * What the print actions need to know about the label printers: whether and which one can print, with the hints of
 * ui-routes.md "Print actions (changed)". Shares the 30 s poll of `usePrinters`.
 */
export function usePrintAvailability(): PrintAvailability {
  const { labelPrinters, defaultPrinter, available, loading, error } = usePrinters(POLL_MS);
  return useMemo(() => {
    const hasLabelPrinter = labelPrinters.length > 0;
    const anyAvailable = available.length > 0;
    const defaultAvailable = defaultPrinter?.available === true;
    let hint: string | null = null;
    // A failed poll says nothing about the printers: no hint then, the server refuses a job if it must.
    if (!loading && !error) {
      if (!hasLabelPrinter) hint = t("labels.printer.noLabelPrinter");
      else if (!anyAvailable) hint = t("labels.printer.noneConnected");
    }
    const defaultHint =
      defaultPrinter && !defaultAvailable
        ? t("labels.quick.disabled", {
            printer: defaultPrinter.name,
            status: printerStatusShortText(defaultPrinter.status as PrinterStatus),
          })
        : null;
    return {
      hasLabelPrinter,
      anyAvailable,
      defaultPrinter,
      defaultAvailable,
      hint,
      defaultHint,
      loading,
    };
  }, [labelPrinters, defaultPrinter, available, loading, error]);
}
