import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { PrinterIcon, PrinterStackIcon, TrashIcon } from "../../components/Icons";
import { RowActionButton } from "../../components/RowActionButton";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { LabelPrintDialog } from "../labels/LabelPrintDialog";
import {
  labelFailureText,
  labelNetworkErrorText,
  labelSentToText,
  labelSuccessText,
  labelUnknownText,
} from "../labels/labelTexts";
import { useLabelPrint } from "../labels/useLabelPrint";
import { usePrintAvailability } from "../printers/usePrintAvailability";
import { useIsPhone } from "../../shell/useIsPhone";
import { formatQuantity } from "../../lib/formatQuantity";
import {
  cellKey,
  correctionChange,
  correctionNewCount,
  grandTotal,
  lineTotal,
  problemMessage,
  problemText,
  readCell,
  type EditorLine,
  type EditorState,
  type Problem,
} from "./movementDocument";
import type { MovementType } from "./types";
import styles from "./MovementLines.module.css";
import { Badge } from "../../components/Badge";
import { readAnyPrintDialog } from "../labels/printDialogRestore";

export interface MovementLinesProps {
  state: EditorState;
  locationName: (id: string) => string;
  /** The problems to show: empty until the first attempt to finalize, then what is still wrong. */
  problems: readonly Problem[];
  /** Focus the first field of this line; a new `nonce` asks again for the same line. */
  focusRequest: { lineId: string; nonce: number } | null;
  /** A field changed (the text as typed). `column` is the location of a delivery, or `quantity` / `newCount` (transfer, correction). */
  onCellChange: (lineId: string, column: string, text: string) => void;
  /** A field was left or Enter was pressed in it; the editor asks for the confirmation of a decimal value. */
  onCellCommit: (lineId: string, column: string, input: HTMLInputElement) => void;
  onRemove: (lineId: string) => void;
  /** Where the outcome of a direct label print goes (the status bar). Without it, deliveries offer no print buttons. */
  onPrintMessage?: (message: StatusMessage) => void;
}

/** The most labels one print request may carry. */
const MAX_LABELS = 50;

/** What the quantity dialog of a line starts with. */
interface PrintDialog {
  articleId: string;
  prefill: number;
  hint?: string;
  limitMessage?: string;
}

interface Message {
  tone: "hint" | "error";
  text: string;
}

/**
 * The lines of a movement: a table with one row per line and on phones cards (ui-routes "Movement editor" item 4). Each type has
 * its columns: a delivery one count column per location, a transfer the stock at the source and the count, a correction the
 * location, the stock, the new count and the change.
 */
export function MovementLines(props: MovementLinesProps) {
  const { state, locationName, problems, focusRequest } = props;
  const phone = useIsPhone();
  const inputs = useRef(new Map<string, HTMLInputElement>());
  const [touched, setTouched] = useState<ReadonlySet<string>>(new Set());
  const handled = useRef(0);
  const session = useSession();
  const { print } = useLabelPrint();
  const availability = usePrintAvailability();
  // A line's quantity dialog left for the printer page is opened again on return (printDialogRestore.ts).
  const [restoredLine] = useState(() => {
    const entry = readAnyPrintDialog("article");
    return entry && state.lines.some((line) => line.article?.id === entry.target) ? entry : null;
  });
  const [dialog, setDialog] = useState<PrintDialog | null>(() =>
    restoredLine ? { articleId: restoredLine.target, prefill: 1 } : null,
  );
  const [printingLine, setPrintingLine] = useState<string | null>(null);
  const { onPrintMessage } = props;
  const canPrint =
    state.type === "delivery" &&
    onPrintMessage !== undefined &&
    session.hasPermission("labels.print");

  // Moves the focus to the first field of the requested line, once per request.
  useEffect(() => {
    if (!focusRequest || handled.current === focusRequest.nonce) return;
    const line = state.lines.find((l) => l.id === focusRequest.lineId);
    const first = line && firstColumn(state.type, state.locationIds);
    const input = line && first ? inputs.current.get(cellKey(line.id, first)) : undefined;
    if (input) {
      handled.current = focusRequest.nonce;
      input.focus();
      input.select();
    }
  }, [focusRequest, state]);

  if (state.lines.length === 0) {
    const noLines = problems.some((p) => p.code === "noLines");
    return (
      <div className={styles.empty}>
        <p>{t("stock.lines.empty")}</p>
        {noLines && (
          <p role="alert" className={styles.error}>
            {t("stock.error.noLines")}
          </p>
        )}
      </div>
    );
  }

  const register = (key: string) => (element: HTMLInputElement | null) => {
    if (element) inputs.current.set(key, element);
    else inputs.current.delete(key);
  };
  const touch = (key: string) =>
    setTouched((previous) => (previous.has(key) ? previous : new Set(previous).add(key)));

  /** The typed text of a field. */
  const valueOf = (line: EditorLine, column: string): string => {
    if (state.type === "delivery") return line.counts[column] ?? "";
    if (state.type === "correction" && column === "newCount") return line.newCount;
    return line.quantity;
  };

  const messages = (line: EditorLine): Message[] => {
    const result: Message[] = [];
    const seen = new Set<string>();
    const add = (text: string) => {
      if (!seen.has(text)) {
        seen.add(text);
        result.push({ tone: "error", text });
      }
    };
    if (line.article === null) add(t("stock.error.articleDeleted"));
    if (line.article !== null && !line.article.isActive) add(t("stock.error.articleInactive"));

    if (state.type === "delivery") {
      for (const locationId of state.locationIds) {
        const cell = readCell(line.counts[locationId] ?? "");
        if (cell.kind === "invalid" && touched.has(cellKey(line.id, locationId))) {
          add(
            `${locationName(locationId)}: ${t(problemMessage({ ...cell, lineId: line.id, locationId }))}`,
          );
        }
      }
    }

    if (state.type === "transfer") {
      const cell = readCell(line.quantity);
      if (cell.kind === "invalid" && touched.has(cellKey(line.id, "quantity"))) {
        add(t(problemMessage({ ...cell, lineId: line.id, locationId: "quantity" })));
      }
      if (cell.kind === "value" && line.available !== null && cell.value > line.available) {
        add(t("stock.lines.onlyAvailable", { n: formatQuantity(line.available) }));
      }
    }

    if (state.type === "correction") {
      for (const column of ["quantity", "newCount"] as const) {
        const cell = readCell(valueOf(line, column), true);
        if (cell.kind === "invalid" && touched.has(cellKey(line.id, column))) {
          add(t(problemMessage({ ...cell, lineId: line.id, locationId: column })));
        }
      }
      const change = correctionChange(line);
      const newCount = correctionNewCount(line);
      if (
        change === 0 &&
        (touched.has(cellKey(line.id, "quantity")) || touched.has(cellKey(line.id, "newCount")))
      ) {
        add(t("stock.lines.zeroChange"));
      }
      if (newCount !== null && newCount < 0 && line.available !== null) {
        add(t("stock.lines.belowZero", { n: formatQuantity(line.available) }));
      }
    }

    for (const problem of problems) {
      if (!("lineId" in problem) || problem.lineId !== line.id || problem.code === "articleDeleted")
        continue;
      // A correction's zero change is said by its own message above.
      if (state.type === "correction" && problem.code === "zeroQuantity") continue;
      // The stock checks are said by the line's own messages above (`onlyAvailable`, `belowZero`).
      if (problem.code === "exceedsStock" || problem.code === "belowZero") continue;
      const where =
        state.type === "delivery" && "locationId" in problem && problem.locationId
          ? `${locationName(problem.locationId)}: `
          : "";
      add(`${where}${problemText(problem)}`);
    }
    return result;
  };

  /** True for a field that is wrong and should say so. */
  const isInvalid = (line: EditorLine, column: string, first: boolean) => {
    const cell = readCell(valueOf(line, column), state.type === "correction");
    if (cell.kind === "invalid" && touched.has(cellKey(line.id, column))) return true;
    if (
      state.type === "transfer" &&
      cell.kind === "value" &&
      line.available !== null &&
      cell.value > line.available
    ) {
      return true;
    }
    if (state.type === "correction" && touched.has(cellKey(line.id, column))) {
      const change = correctionChange(line);
      const newCount = correctionNewCount(line);
      if (change === 0 || (newCount !== null && newCount < 0)) return true;
    }
    return problems.some(
      (p) =>
        "lineId" in p &&
        p.lineId === line.id &&
        (("locationId" in p && p.locationId === column) ||
          ((p.code === "zeroQuantity" || p.code === "vendorMismatch") && first)),
    );
  };

  const total = grandTotal(state);
  const footer = t("stock.lines.footer", {
    lines: state.lines.length,
    total: formatQuantity(total),
  });

  /** One typed field: a count, the transfer's count, or one of the correction's two values. */
  const field = (
    line: EditorLine,
    column: string,
    index: number,
    describedBy?: string,
  ): ReactNode => {
    const key = cellKey(line.id, column);
    const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
      if (event.key === "Enter") {
        // Enter never submits anything: it leaves the field, which asks for a decimal confirmation.
        event.preventDefault();
        event.currentTarget.blur();
      }
    };
    const label = fieldLabel(state.type, column, line.articleName, locationName);
    const entered =
      state.type === "correction" &&
      valueOf(line, column) !== "" &&
      column === (line.enteredAs === "newCount" ? "newCount" : "quantity");
    return (
      <>
        <input
          ref={register(key)}
          type="text"
          role="spinbutton"
          inputMode="decimal"
          autoComplete="off"
          className={styles.count}
          value={valueOf(line, column)}
          aria-label={label}
          aria-invalid={isInvalid(line, column, index === 0) ? true : undefined}
          aria-describedby={describedBy}
          disabled={line.article === null}
          onChange={(event) => props.onCellChange(line.id, column, event.target.value)}
          onBlur={(event) => {
            touch(key);
            props.onCellCommit(line.id, column, event.currentTarget);
          }}
          onKeyDown={onKeyDown}
        />
        {entered && <span className={styles.entered}>{t("stock.lines.entered")}</span>}
      </>
    );
  };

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

  /** The two print buttons of a delivery line. */
  const printButtons = (line: EditorLine) => {
    if (!canPrint) return null;
    const name = line.articleName;
    const total = lineTotal(line, state.locationIds);
    const rounded = Math.ceil(total);
    const noEan = !line.article?.mainEan;
    const running = printingLine === line.id;
    const { hint, defaultHint, defaultPrinter, defaultAvailable, anyAvailable } = availability;
    const reason = noEan ? t("labels.line.noEan") : undefined;
    const describedBy = noEan ? eanHintId(line) : undefined;
    return (
      <>
        <RowActionButton
          label={t("labels.line.printLabel", { name })}
          tone="info"
          icon={<PrinterIcon />}
          disabled={noEan || running || !anyAvailable}
          disabledReason={reason ?? hint ?? undefined}
          describedBy={describedBy}
          onClick={() =>
            line.article && setDialog({ articleId: line.article.id, prefill: Math.max(1, rounded) })
          }
        />
        <RowActionButton
          label={
            running
              ? t("labels.line.printing")
              : defaultPrinter
                ? t("labels.quick.title", { count: rounded, printer: defaultPrinter.name, name })
                : t("labels.line.printTotalLabel", { count: rounded, name })
          }
          tone="info"
          icon={<PrinterStackIcon />}
          disabled={noEan || running || total <= 0 || !defaultAvailable}
          disabledReason={reason ?? hint ?? defaultHint ?? undefined}
          describedBy={describedBy}
          onClick={() => void printTotal(line, total)}
        />
      </>
    );
  };

  /** The visible hint of a delivery line without a main EAN (ui-routes "No main EAN"); the print buttons describe themselves by it. */
  const noEanHint = (line: EditorLine) =>
    canPrint && !line.article?.mainEan ? (
      <p id={eanHintId(line)} className={styles.noEanHint}>
        {t("labels.line.noEan")}
      </p>
    ) : null;

  const removeButton = (line: EditorLine) => (
    <button
      type="button"
      tabIndex={0}
      className={styles.remove}
      aria-label={t("stock.lines.remove", { name: line.articleName })}
      title={t("stock.lines.remove", { name: line.articleName })}
      onClick={() => props.onRemove(line.id)}
    >
      <TrashIcon />
    </button>
  );

  const articleName = (line: EditorLine) => (
    <>
      <span className={styles.name}>{line.articleName}</span>
      {line.article && !line.article.isActive && (
        <Badge className={styles.badgeGap}>{t("stock.badge.inactive")}</Badge>
      )}
    </>
  );

  const messageList = (line: EditorLine, id: string) => {
    const list = messages(line);
    return list.length === 0 ? null : (
      <div id={id} className={styles.messages}>
        {list.map((message) => (
          <p key={message.text} className={message.tone === "error" ? styles.error : styles.hint}>
            {message.text}
          </p>
        ))}
      </div>
    );
  };

  const stockText = (value: number | null) => (value === null ? "" : formatQuantity(value));

  // The columns between the article and the actions, per type: the header and the table cells.
  const headers = columnHeaders(state, locationName);

  const printDialog = dialog && onPrintMessage && (
    <LabelPrintDialog
      {...dialog}
      restoring={restoredLine !== null && dialog.articleId === restoredLine.target}
      onClose={() => setDialog(null)}
      onPrinted={({ labelCount, articleName, printerName }) => {
        setDialog(null);
        onPrintMessage({
          tone: "success",
          text: labelSentToText(labelCount, articleName, printerName),
        });
      }}
    />
  );

  if (phone) {
    return (
      <div>
        {printDialog}
        <ul className={styles.cards} aria-label={t("stock.lines.caption")}>
          {state.lines.map((line) => {
            const messageId = `${line.id}-messages`;
            const list = messageList(line, messageId);
            return (
              <li key={line.id} className={styles.card}>
                <div className={styles.cardHead}>
                  <div className={styles.cardTitle}>
                    {articleName(line)}
                    {noEanHint(line)}
                  </div>
                  <div className={styles.cardActions}>
                    {printButtons(line)}
                    {removeButton(line)}
                  </div>
                </div>
                <div className={styles.cardCounts}>
                  {cardFields(state, line, locationName, stockText).map((item, index) => (
                    <div key={item.key} className={styles.cardCount}>
                      <span aria-hidden="true">{item.label}</span>
                      {item.input
                        ? field(line, item.key, index, list ? messageId : undefined)
                        : item.value}
                    </div>
                  ))}
                </div>
                {state.type === "delivery" && (
                  <p className={styles.cardTotal}>
                    {t("stock.lines.column.total")}:{" "}
                    <span className={styles.numeric}>
                      {formatQuantity(lineTotal(line, state.locationIds))}
                    </span>
                  </p>
                )}
                {list}
              </li>
            );
          })}
        </ul>
        <p role="status" className={styles.footer}>
          {footer}
        </p>
      </div>
    );
  }

  return (
    <div className={styles.wrap}>
      {printDialog}
      <table className={styles.table}>
        <caption className={styles.hidden}>{t("stock.lines.caption")}</caption>
        <thead>
          <tr>
            <th scope="col">{t("stock.lines.column.article")}</th>
            {headers.map((header) => (
              <th
                key={header.key}
                scope="col"
                className={header.numeric ? styles.numeric : undefined}
              >
                {header.label}
              </th>
            ))}
            <th scope="col" className={canPrint ? styles.actionsPrint : styles.actions}>
              <span className={styles.hidden}>{t("stock.lines.column.actions")}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {state.lines.map((line) => {
            const messageId = `${line.id}-messages`;
            const list = messageList(line, messageId);
            const describedBy = list ? messageId : undefined;
            return (
              <tr key={line.id}>
                <td className={styles.article}>
                  {articleName(line)}
                  {noEanHint(line)}
                  {list}
                </td>
                {state.type === "delivery" &&
                  state.locationIds.map((locationId, index) => (
                    <td key={locationId}>{field(line, locationId, index, describedBy)}</td>
                  ))}
                {state.type === "delivery" && (
                  <td className={styles.numeric}>
                    {formatQuantity(lineTotal(line, state.locationIds))}
                  </td>
                )}
                {state.type === "transfer" && (
                  <>
                    <td className={styles.numeric}>{stockText(line.available)}</td>
                    <td>{field(line, "quantity", 0, describedBy)}</td>
                  </>
                )}
                {state.type === "correction" && (
                  <>
                    <td>{locationName(line.locationId)}</td>
                    <td className={styles.numeric}>{stockText(line.available)}</td>
                    <td>{field(line, "newCount", 0, describedBy)}</td>
                    <td>{field(line, "quantity", 1, describedBy)}</td>
                  </>
                )}
                <td className={canPrint ? styles.actionsPrint : styles.actions}>
                  <div className={styles.rowActions}>
                    {printButtons(line)}
                    {removeButton(line)}
                  </div>
                </td>
              </tr>
            );
          })}
        </tbody>
        <tfoot>
          <tr>
            <td colSpan={headers.length + 2}>
              <span role="status">{footer}</span>
            </td>
          </tr>
        </tfoot>
      </table>
    </div>
  );
}

/** The id of the visible "no main EAN" hint of a line. */
function eanHintId(line: EditorLine): string {
  return `${line.id}-no-ean`;
}

/** The header cells between the article and the actions, per type. */
function columnHeaders(
  state: EditorState,
  locationName: (id: string) => string,
): { key: string; label: string; numeric: boolean }[] {
  switch (state.type) {
    case "delivery":
      return [
        ...state.locationIds.map((id) => ({ key: id, label: locationName(id), numeric: true })),
        { key: "total", label: t("stock.lines.column.total"), numeric: true },
      ];
    case "transfer":
      return [
        {
          key: "stock",
          label: t("stock.lines.column.stockAt", {
            location: locationName(state.sourceLocationId),
          }),
          numeric: true,
        },
        { key: "quantity", label: t("stock.lines.column.quantity"), numeric: true },
      ];
    case "correction":
      return [
        { key: "location", label: t("stock.lines.column.location"), numeric: false },
        { key: "stock", label: t("stock.lines.column.stock"), numeric: true },
        { key: "newCount", label: t("stock.lines.column.newCount"), numeric: true },
        { key: "quantity", label: t("stock.lines.column.change"), numeric: true },
      ];
  }
}

/** The fields of a phone card, in order: inputs with their label, or read-only values. */
function cardFields(
  state: EditorState,
  line: EditorLine,
  locationName: (id: string) => string,
  stockText: (value: number | null) => string,
): { key: string; label: string; input: boolean; value?: string }[] {
  switch (state.type) {
    case "delivery":
      return state.locationIds.map((id) => ({
        key: id,
        label: locationName(id),
        input: true,
      }));
    case "transfer":
      return [
        {
          key: "stock",
          label: t("stock.lines.column.stockAt", {
            location: locationName(state.sourceLocationId),
          }),
          input: false,
          value: stockText(line.available),
        },
        { key: "quantity", label: t("stock.lines.column.quantity"), input: true },
      ];
    case "correction":
      return [
        {
          key: "location",
          label: t("stock.lines.column.location"),
          input: false,
          value: locationName(line.locationId),
        },
        {
          key: "stock",
          label: t("stock.lines.column.stock"),
          input: false,
          value: stockText(line.available),
        },
        { key: "newCount", label: t("stock.lines.column.newCount"), input: true },
        { key: "quantity", label: t("stock.lines.column.change"), input: true },
      ];
  }
}

/** The accessible name of a field. */
function fieldLabel(
  type: MovementType,
  column: string,
  articleName: string,
  locationName: (id: string) => string,
): string {
  if (type === "delivery") {
    return t("stock.lines.count", { location: locationName(column), article: articleName });
  }
  if (column === "newCount") return t("stock.lines.newCount", { article: articleName });
  if (type === "transfer") return t("stock.lines.quantity", { article: articleName });
  return t("stock.lines.change", { article: articleName });
}

/** The first field of a line, which the focus goes to. */
function firstColumn(type: MovementType, locationIds: readonly string[]): string | undefined {
  switch (type) {
    case "delivery":
      return locationIds[0];
    case "transfer":
      return "quantity";
    case "correction":
      return "newCount";
  }
}
