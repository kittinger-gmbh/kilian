import { useMemo, useState } from "react";
import { Link } from "react-router";
import { t } from "../../i18n/de";
import { SearchableSelect, type SelectOption } from "../../components/SearchableSelect";
import fieldStyles from "../../components/Field.module.css";
import styles from "./PrinterField.module.css";
import { printerStatusText } from "./printerTexts";
import type { Printer, PrinterStatus } from "./types";
import { usePrinters, type UsePrinters } from "./usePrinters";

/** The field is polled every 15 s while a print dialog is open (ui-routes.md, "Print dialogs"). */
const POLL_MS = 15_000;

export interface PrinterChoice {
  /** The shared printer poll of the dialog. */
  printers: UsePrinters;
  /** The printer chosen by the User, else the default when it is available; `undefined`: none. */
  selected: Printer | undefined;
  /** The User's choice. A poll never replaces it. */
  select: (id: string) => void;
}

/**
 * The printer of a print dialog: the User's choice, or the default printer while it is available. A User's choice is kept
 * across polls (even when the printer becomes unavailable: the server refuses then); a choice that vanished from the
 * list reads as none.
 */
export function usePrinterChoice(initialId: string | null = null): PrinterChoice {
  const printers = usePrinters(POLL_MS);
  const [chosenId, setChosenId] = useState<string | null>(initialId);
  const { labelPrinters, defaultPrinter } = printers;
  const selected = useMemo(() => {
    if (chosenId !== null) return labelPrinters.find((printer) => printer.id === chosenId);
    return defaultPrinter?.available ? defaultPrinter : undefined;
  }, [chosenId, labelPrinters, defaultPrinter]);
  return { printers, selected, select: setChosenId };
}

export interface PrinterFieldProps {
  choice: PrinterChoice;
  /** Shown under the field, e.g. "Bitte einen Drucker wählen.". */
  error?: string | null;
  /** Id of the combobox, so a dialog can move the focus to it. */
  id?: string;
  /** Called before the "Druckerstatus" link is followed: the dialog keeps its entries (printDialogRestore.ts). */
  onOpenStatus?: () => void;
}

/** "Drucker": the label printers, " – {status}" when not ready, unavailable ones disabled. */
export function PrinterField({ choice, error, id, onOpenStatus }: PrinterFieldProps) {
  const { labelPrinters } = choice.printers;
  const labelId = `${id ?? "printer-field"}-label`;
  const errorId = `${id ?? "printer-field"}-error`;
  const options = useMemo<SelectOption[]>(
    () =>
      labelPrinters.map((printer) => ({
        value: printer.id,
        label:
          printer.status === "ready"
            ? printer.name
            : t("labels.printer.option", {
                name: printer.name,
                status: printerStatusText({ ...printer, status: printer.status as PrinterStatus }),
              }),
        disabled: !printer.available,
      })),
    [labelPrinters],
  );

  return (
    <div className={fieldStyles.field}>
      <span id={labelId} className={fieldStyles.label}>
        {t("labels.printer.label")}
      </span>
      <SearchableSelect
        id={id}
        label={t("labels.printer.label")}
        labelledBy={labelId}
        describedBy={error ? errorId : undefined}
        invalid={Boolean(error)}
        value={choice.selected?.id ?? ""}
        onChange={choice.select}
        options={options}
        placeholder={t("labels.printer.choose")}
      />
      {choice.selected && (
        <PrinterStatusLink
          printerId={choice.selected.id}
          onOpen={onOpenStatus}
          className={styles.link}
        />
      )}
      {error && (
        <p id={errorId} role="alert" className={fieldStyles.error}>
          {error}
        </p>
      )}
    </div>
  );
}

/** The "Druckerstatus" link to the printer page (ui-routes.md "Print dialogs"); the dialog keeps its entries first. */
export function PrinterStatusLink({
  printerId,
  onOpen,
  className,
}: {
  printerId: string;
  onOpen?: () => void;
  className?: string;
}) {
  return (
    <Link className={className} to={`/drucker/${encodeURIComponent(printerId)}`} onClick={onOpen}>
      {t("labels.printer.statusLink")}
    </Link>
  );
}
