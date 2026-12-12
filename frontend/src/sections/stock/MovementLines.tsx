import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { PrinterIcon, PrinterStackIcon, TrashIcon } from "../../components/Icons";
import { RowActionButton } from "../../components/RowActionButton";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { LabelPrintDialog } from "../labels/LabelPrintDialog";
import { labelSentToText } from "../labels/labelTexts";
import { useIsPhone } from "../../shell/useIsPhone";
import { formatQuantity } from "../../lib/formatQuantity";
import {
  cellKey,
  grandTotal,
  lineTotal,
  type EditorLine,
  type EditorState,
  type Problem,
} from "./movementDocument";
import {
  cardFields,
  columnHeaders,
  eanHintId,
  fieldLabel,
  firstColumn,
  lineValue,
} from "./movementLineColumns";
import { isFieldInvalid, lineMessages, type LineCheck } from "./movementLineMessages";
import { useLinePrint } from "./useLinePrint";
import styles from "./MovementLines.module.css";
import { Badge } from "../../components/Badge";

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
  const { onPrintMessage } = props;
  const { availability, restoredLine, dialog, setDialog, printingLine, printTotal } = useLinePrint(
    state.lines,
    onPrintMessage,
  );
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

  const check: LineCheck = { state, locationName, problems, touched };
  const valueOf = (line: EditorLine, column: string) => lineValue(state.type, line, column);
  const messages = (line: EditorLine) => lineMessages(check, line);
  const isInvalid = (line: EditorLine, column: string, first: boolean) =>
    isFieldInvalid(check, line, column, first);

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
