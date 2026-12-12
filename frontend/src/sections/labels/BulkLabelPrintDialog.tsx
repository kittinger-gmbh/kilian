import { useEffect, useId, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { useLocation } from "react-router";
import tableStyles from "../../components/ListTable.module.css";
import { t } from "../../i18n/de";
import { formatQuantity } from "../../lib/formatQuantity";
import { labelFailureText, labelNetworkErrorText, labelPrinterOutcomeText } from "./labelTexts";
import { PrinterField, PrinterStatusLink, usePrinterChoice } from "../printers/PrinterField";
import { consumePrintDialog, readPrintDialog, rememberPrintDialog } from "./printDialogRestore";
import { useLabelPrint } from "./useLabelPrint";
import styles from "./BulkLabelPrintDialog.module.css";
import type { LabelPrintItem } from "./types";

/** The most labels one line may carry (FR-015, FR-021a: the limit applies to each line). */
const MAX_LABELS = 50;
const FOCUSABLE = "button:not([disabled]), input:not([disabled])";

/** One line of the finalized delivery: the article, its line total and its main EAN (null: no EAN). */
export interface BulkLabelPrintLine {
  id: string;
  articleId: string;
  articleName: string;
  /** The line total: a number, or text with a comma as delivery lines may show it ("2,5"). */
  quantity: number | string;
  mainEan: string | null;
}

export interface BulkLabelPrintDialogProps {
  lines: BulkLabelPrintLine[];
  /** Cancel or Esc; the caller closes the dialog. Not called after a successful print. */
  onClose: () => void;
  /** The labels were sent in one job; the caller closes the dialog and reports in the status bar. */
  onPrinted: (result: { labelCount: number; articleCount: number; printerName: string }) => void;
  /** The page returns from "Druckerstatus": the entries kept for this page are restored (printDialogRestore.ts). */
  restoring?: boolean;
}

/** The line total as a number, with a decimal comma read as a point. */
function totalOf(quantity: number | string): number {
  const total = typeof quantity === "number" ? quantity : Number(quantity.trim().replace(",", "."));
  return Number.isFinite(total) ? total : 0;
}

/** The label count a line starts with: the total rounded up (2.5 becomes 3). */
function prefillOf(quantity: number | string): number {
  return Math.ceil(Math.round(totalOf(quantity) * 1000) / 1000);
}

/** Whole numbers from 0 to 50 only; a decimal, a sign or a larger number is refused. */
function parseCount(value: string): number | null {
  if (!/^\d+$/.test(value.trim())) return null;
  const count = Number(value.trim());
  return count >= 0 && count <= MAX_LABELS ? count : null;
}

/**
 * "Alle Etiketten drucken" of a finalized delivery (FR-021a, contract "Bulk dialog"): one field per line with a main EAN,
 * prefilled with the rounded-up total, and one print job for all lines with a count above 0.
 */
export function BulkLabelPrintDialog({
  lines,
  onClose,
  onPrinted,
  restoring = false,
}: BulkLabelPrintDialogProps) {
  const { print, busy } = useLabelPrint();
  const location = useLocation();
  const [restored] = useState(() =>
    restoring ? readPrintDialog("bulk", location.pathname) : null,
  );
  const printerChoice = usePrinterChoice(restored?.printerId ?? null);
  const dialogRef = useRef<HTMLDialogElement>(null);
  const inputs = useRef(new Map<string, HTMLInputElement>());
  const titleId = useId();
  const totalId = useId();
  const printerFieldId = useId();
  const [printerError, setPrinterError] = useState<string | null>(null);
  const [values, setValues] = useState<Record<string, string>>(() => ({
    ...Object.fromEntries(lines.map((line) => [line.id, String(prefillOf(line.quantity))])),
    ...restored?.values,
  }));
  const [invalidIds, setInvalidIds] = useState<string[]>([]);
  const [noneError, setNoneError] = useState(false);
  const [printError, setPrintError] = useState<string | null>(null);
  const [printErrorPrinterId, setPrintErrorPrinterId] = useState<string | null>(null);

  const withEan = lines.filter((line) => line.mainEan !== null);
  const counted = withEan.map((line) => ({
    line,
    count: parseCount(values[line.id] ?? ""),
  }));
  const labelCount = counted.reduce((sum, { count }) => sum + (count ?? 0), 0);
  const articleCount = counted.filter(({ count }) => (count ?? 0) > 0).length;

  // Opens the native dialog and focuses the first count. Closing (unmount) returns focus to the opener.
  useEffect(() => {
    const dialog = dialogRef.current;
    if (!dialog) return;
    const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    if (!dialog.hasAttribute("open")) dialog.showModal();
    const first = withEan[0];
    const firstInput = first ? inputs.current.get(first.id) : undefined;
    firstInput?.focus();
    firstInput?.select();
    return () => {
      if (dialog.hasAttribute("open")) dialog.close();
      opener?.focus();
    };
    // Only on opening: the lines are read once, the counts are the person's from here on.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // A restored entry is taken once; a later opening starts from the prefill again.
  useEffect(() => {
    if (restored) consumePrintDialog();
  }, [restored]);

  const keepEntries = () =>
    rememberPrintDialog({
      kind: "bulk",
      target: location.pathname,
      values,
      printerId: printerChoice.selected?.id,
    });

  const cancel = () => {
    consumePrintDialog();
    onClose();
  };

  const onKeyDown = (event: KeyboardEvent<HTMLDialogElement>) => {
    if (event.key === "Escape") {
      event.preventDefault();
      cancel();
      return;
    }
    if (event.key !== "Tab") return;
    const items = Array.from(event.currentTarget.querySelectorAll<HTMLElement>(FOCUSABLE));
    const first = items[0];
    const last = items[items.length - 1];
    if (!first || !last) return;
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  };

  const changeValue = (id: string, value: string) => {
    setValues((current) => ({ ...current, [id]: value }));
    setInvalidIds((current) => current.filter((invalid) => invalid !== id));
    setNoneError(false);
    setPrintError(null);
  };

  const confirm = async (event: FormEvent) => {
    event.preventDefault();
    if (busy) return;
    const printer = printerChoice.selected;
    if (!printer) {
      setPrinterError(t("labels.printer.chooseFirst"));
      setPrintError(null);
      setPrintErrorPrinterId(null);
      dialogRef.current?.querySelector<HTMLElement>(`[id="${printerFieldId}"]`)?.focus();
      return;
    }
    const invalid = counted.filter(({ count }) => count === null).map(({ line }) => line.id);
    if (invalid.length > 0) {
      setInvalidIds(invalid);
      setNoneError(false);
      setPrintError(null);
      inputs.current.get(invalid[0] ?? "")?.focus();
      return;
    }
    const items: LabelPrintItem[] = counted
      .filter(({ count }) => (count ?? 0) > 0)
      .map(({ line, count }) => ({ articleId: line.articleId, count: count ?? 0 }));
    if (items.length === 0) {
      setInvalidIds([]);
      setNoneError(true);
      setPrintError(null);
      return;
    }
    setInvalidIds([]);
    setNoneError(false);
    setPrintError(null);
    setPrintErrorPrinterId(null);
    const outcome = await print(items, printer.id);
    if (!outcome) return;
    const printerText = labelPrinterOutcomeText(outcome, printer.name);
    if (printerText !== null) {
      // The printer was deleted or cannot take a job: reload the field so the list shows what is there now.
      if (outcome.status !== "unknown") void printerChoice.printers.refresh();
      setPrintError(printerText);
      setPrintErrorPrinterId(printer.id);
      return;
    }
    switch (outcome.status) {
      case "sent":
        consumePrintDialog();
        onPrinted({
          labelCount: outcome.labelCount,
          articleCount: outcome.articleCount,
          printerName: printer.name,
        });
        return;
      case "failed":
        setPrintError(labelFailureText(outcome.reason));
        return;
      case "noEan":
        setPrintError(t("labels.dialog.noEan"));
        return;
      case "priceTooHigh":
        setPrintError(t("labels.priceTooHigh"));
        return;
      default:
        setPrintError(labelNetworkErrorText());
    }
  };

  return (
    <dialog
      ref={dialogRef}
      className={styles.dialog}
      aria-labelledby={titleId}
      onKeyDown={onKeyDown}
      onCancel={(event) => {
        event.preventDefault();
        cancel();
      }}
    >
      <h2 id={titleId} className={styles.title}>
        {t("labels.bulk.title")}
      </h2>
      <form noValidate onSubmit={(event) => void confirm(event)}>
        <PrinterField
          id={printerFieldId}
          onOpenStatus={keepEntries}
          choice={{
            ...printerChoice,
            select: (id) => {
              setPrinterError(null);
              printerChoice.select(id);
            },
          }}
          error={printerError}
        />
        <div className={styles.scroll}>
          <table className={`${tableStyles.table} ${styles.table}`}>
            <thead>
              <tr>
                <th scope="col">{t("labels.bulk.column.article")}</th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("labels.bulk.column.quantity")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("labels.bulk.column.labels")}
                </th>
              </tr>
            </thead>
            <tbody>
              {lines.map((line) => {
                const total = totalOf(line.quantity);
                const rounded = !Number.isInteger(Math.round(total * 1000) / 1000);
                const roundedId = `${totalId}-${line.id}-rounded`;
                const errorId = `${totalId}-${line.id}-error`;
                const invalid = invalidIds.includes(line.id);
                const describedBy =
                  [rounded ? roundedId : null, invalid ? errorId : null]
                    .filter(Boolean)
                    .join(" ") || undefined;
                return (
                  <tr key={line.id}>
                    <td className={tableStyles.name} data-label={t("labels.bulk.column.article")}>
                      {line.articleName}
                    </td>
                    <td
                      className={tableStyles.numeric}
                      data-label={t("labels.bulk.column.quantity")}
                    >
                      {formatQuantity(total)}
                    </td>
                    <td className={tableStyles.numeric} data-label={t("labels.bulk.column.labels")}>
                      {line.mainEan === null ? (
                        <span className={styles.muted}>{t("labels.bulk.skipped")}</span>
                      ) : (
                        <div className={styles.count}>
                          <input
                            ref={(element) => {
                              if (element) inputs.current.set(line.id, element);
                              else inputs.current.delete(line.id);
                            }}
                            type="text"
                            inputMode="numeric"
                            autoComplete="off"
                            aria-label={t("labels.bulk.field", { name: line.articleName })}
                            aria-invalid={invalid ? "true" : undefined}
                            aria-describedby={describedBy}
                            value={values[line.id] ?? ""}
                            onChange={(event) => changeValue(line.id, event.target.value)}
                          />
                          {rounded && (
                            <span id={roundedId} className={styles.muted}>
                              {t("labels.bulk.rounded")}
                            </span>
                          )}
                          {invalid && (
                            <span id={errorId} role="alert" className={styles.error}>
                              {t("labels.bulk.error.count")}
                            </span>
                          )}
                        </div>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
        <p id={totalId} role="status" className={styles.total}>
          {t("labels.bulk.total", { labels: labelCount, articles: articleCount })}
        </p>
        {noneError && (
          <p role="alert" className={styles.error}>
            {t("labels.bulk.error.none")}
          </p>
        )}
        {printError && (
          <p role="alert" className={styles.error}>
            <span>{printError}</span>
            {printErrorPrinterId && (
              <>
                {" "}
                <PrinterStatusLink printerId={printErrorPrinterId} onOpen={keepEntries} />
              </>
            )}
          </p>
        )}
        <div className={styles.actions}>
          <button type="button" tabIndex={0} onClick={cancel}>
            {t("labels.cancel")}
          </button>
          <button type="submit" tabIndex={0} className={styles.primary} disabled={busy}>
            {busy ? t("labels.printing") : t("labels.print")}
          </button>
        </div>
      </form>
    </dialog>
  );
}
