import { useEffect, useRef, useState, type KeyboardEvent } from "react";
import { TrashIcon } from "../../components/Icons";
import { t } from "../../i18n/de";
import { useIsPhone } from "../../shell/useIsPhone";
import { formatQuantity } from "./formatQuantity";
import {
  cellKey,
  grandTotal,
  lineTotal,
  problemMessage,
  readCell,
  type EditorLine,
  type EditorState,
  type Problem,
} from "./movementDocument";
import type { MovementType } from "./types";
import styles from "./MovementLines.module.css";

export interface MovementLinesProps {
  state: EditorState;
  locationName: (id: string) => string;
  /** The problems to show: empty until the first attempt to finalize, then what is still wrong. */
  problems: readonly Problem[];
  /** Focus the first count of this line; a new `nonce` asks again for the same line. */
  focusRequest: { lineId: string; nonce: number } | null;
  /** A count field changed (the text as typed). */
  onCellChange: (lineId: string, locationId: string, text: string) => void;
  /** A count field was left or Enter was pressed in it; the editor asks for the confirmation of a decimal value. */
  onCellCommit: (lineId: string, locationId: string, input: HTMLInputElement) => void;
  onRemove: (lineId: string) => void;
}

interface Message {
  tone: "hint" | "error";
  text: string;
}

/**
 * The lines of a movement: a table with one count column per location on wider screens and cards on phones (ui-routes
 * "Movement editor" item 4). Only the delivery columns exist so far; transfer (US5) and correction (US6) add their columns
 * where `type` is switched below.
 */
export function MovementLines(props: MovementLinesProps) {
  const { state, locationName, problems, focusRequest } = props;
  const phone = useIsPhone();
  const inputs = useRef(new Map<string, HTMLInputElement>());
  const [touched, setTouched] = useState<ReadonlySet<string>>(new Set());
  const handled = useRef(0);

  // Moves the focus to the first count of the requested line, once per request.
  useEffect(() => {
    if (!focusRequest || handled.current === focusRequest.nonce) return;
    const line = state.lines.find((l) => l.id === focusRequest.lineId);
    const first = line && firstFieldKey(state.type, line, state.locationIds);
    const input = first ? inputs.current.get(first) : undefined;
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

  const messages = (line: EditorLine): Message[] => {
    const result: Message[] = [];
    if (line.article !== null && !line.article.isActive) {
      result.push({ tone: "hint", text: t("stock.lines.articleInactive") });
    }
    const seen = new Set<string>();
    const add = (text: string) => {
      if (!seen.has(text)) {
        seen.add(text);
        result.push({ tone: "error", text });
      }
    };
    if (line.article === null) add(t("stock.error.articleDeleted"));
    for (const locationId of state.locationIds) {
      const cell = readCell(line.counts[locationId] ?? "");
      if (cell.kind === "invalid" && touched.has(cellKey(line.id, locationId))) {
        add(
          `${locationName(locationId)}: ${t(problemMessage({ ...cell, lineId: line.id, locationId }))}`,
        );
      }
    }
    for (const problem of problems) {
      if ("lineId" in problem && problem.lineId === line.id && problem.code !== "articleDeleted") {
        const where =
          "locationId" in problem && problem.locationId
            ? `${locationName(problem.locationId)}: `
            : "";
        add(`${where}${t(problemMessage(problem))}`);
      }
    }
    return result;
  };

  /** True for a count field that is wrong and should say so. */
  const isInvalid = (line: EditorLine, locationId: string, first: boolean) => {
    const cell = readCell(line.counts[locationId] ?? "");
    if (cell.kind === "invalid" && touched.has(cellKey(line.id, locationId))) return true;
    return problems.some(
      (p) =>
        "lineId" in p &&
        p.lineId === line.id &&
        (("locationId" in p && p.locationId === locationId) ||
          (p.code === "zeroQuantity" && first)),
    );
  };

  const total = grandTotal(state);
  const footer = t("stock.lines.footer", {
    lines: state.lines.length,
    total: formatQuantity(total),
  });

  const countInput = (
    line: EditorLine,
    locationId: string,
    index: number,
    describedBy?: string,
  ) => {
    const key = cellKey(line.id, locationId);
    const onKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
      if (event.key === "Enter") {
        // Enter never submits anything: it leaves the field, which asks for a decimal confirmation.
        event.preventDefault();
        event.currentTarget.blur();
      }
    };
    return (
      <input
        ref={register(key)}
        type="text"
        role="spinbutton"
        inputMode="decimal"
        autoComplete="off"
        className={styles.count}
        value={line.counts[locationId] ?? ""}
        aria-label={t("stock.lines.count", {
          location: locationName(locationId),
          article: line.articleName,
        })}
        aria-invalid={isInvalid(line, locationId, index === 0) ? true : undefined}
        aria-describedby={describedBy}
        disabled={line.article === null}
        onChange={(event) => props.onCellChange(line.id, locationId, event.target.value)}
        onBlur={(event) => {
          touch(key);
          props.onCellCommit(line.id, locationId, event.currentTarget);
        }}
        onKeyDown={onKeyDown}
      />
    );
  };

  const removeButton = (line: EditorLine) => (
    <button
      type="button"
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
      {line.article && <span className={styles.number}>{line.article.articleNumber}</span>}{" "}
      <span className={styles.name}>{line.articleName}</span>
      {line.article && !line.article.isActive && (
        <span className={styles.badge}>{t("stock.badge.inactive")}</span>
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

  if (!hasColumns(state.type)) return null;

  if (phone) {
    return (
      <div>
        <ul className={styles.cards} aria-label={t("stock.lines.caption")}>
          {state.lines.map((line) => {
            const messageId = `${line.id}-messages`;
            const list = messageList(line, messageId);
            return (
              <li key={line.id} className={styles.card}>
                <div className={styles.cardHead}>
                  <div className={styles.cardTitle}>{articleName(line)}</div>
                  {removeButton(line)}
                </div>
                <div className={styles.cardCounts}>
                  {state.locationIds.map((locationId, index) => (
                    <div key={locationId} className={styles.cardCount}>
                      <span aria-hidden="true">{locationName(locationId)}</span>
                      {countInput(line, locationId, index, list ? messageId : undefined)}
                    </div>
                  ))}
                </div>
                <p className={styles.cardTotal}>
                  {t("stock.lines.column.total")}:{" "}
                  <span className={styles.numeric}>
                    {formatQuantity(lineTotal(line, state.locationIds))}
                  </span>
                </p>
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
      <table className={styles.table}>
        <caption className={styles.hidden}>{t("stock.lines.caption")}</caption>
        <thead>
          <tr>
            <th scope="col">{t("stock.lines.column.article")}</th>
            {state.locationIds.map((locationId) => (
              <th key={locationId} scope="col" className={styles.numeric}>
                {locationName(locationId)}
              </th>
            ))}
            <th scope="col" className={styles.numeric}>
              {t("stock.lines.column.total")}
            </th>
            <th scope="col" className={styles.actions}>
              <span className={styles.hidden}>{t("stock.lines.column.actions")}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          {state.lines.map((line) => {
            const messageId = `${line.id}-messages`;
            const list = messageList(line, messageId);
            return (
              <tr key={line.id}>
                <td className={styles.article}>
                  {articleName(line)}
                  {list}
                </td>
                {state.locationIds.map((locationId, index) => (
                  <td key={locationId}>
                    {countInput(line, locationId, index, list ? messageId : undefined)}
                  </td>
                ))}
                <td className={styles.numeric}>
                  {formatQuantity(lineTotal(line, state.locationIds))}
                </td>
                <td className={styles.actions}>{removeButton(line)}</td>
              </tr>
            );
          })}
        </tbody>
        <tfoot>
          <tr>
            <td colSpan={state.locationIds.length + 3}>
              <span role="status">{footer}</span>
            </td>
          </tr>
        </tfoot>
      </table>
    </div>
  );
}

/** Whether the line list knows the columns of this type (delivery now; transfer and correction follow). */
function hasColumns(type: MovementType): boolean {
  return type === "delivery";
}

/** The first input of a line, which the focus goes to. */
function firstFieldKey(
  type: MovementType,
  line: EditorLine,
  locationIds: readonly string[],
): string | undefined {
  if (type === "delivery") {
    const first = locationIds[0];
    return first === undefined ? undefined : cellKey(line.id, first);
  }
  return undefined;
}
