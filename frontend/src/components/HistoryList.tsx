import { useEffect, useId, useRef, useState } from "react";
import { t } from "../i18n/de";
import { Collapsible } from "./Collapsible";
import { formatDate, formatTime } from "./formatStamp";
import styles from "./HistoryList.module.css";

export type HistoryValue = string | number | boolean | object | null;

export interface HistoryChange {
  field: string;
  old: HistoryValue;
  new: HistoryValue;
}

/** Mirrors the OpenAPI schema HistoryEntry. */
export interface HistoryEntry {
  id: number;
  event: "Created" | "Changed" | "Deactivated" | "Reactivated" | "Deleted" | "Finalized";
  occurredAt: string;
  by: string;
  /** Cascaded status changes: the category the Admin acted on, as named at that time. */
  causedBy?: { id: string; displayName: string } | null;
  changes: HistoryChange[];
}

export interface Stamp {
  at: string;
  by?: string | null;
}

/** How a kind of item labels and formats its history fields. */
export interface HistoryFormat {
  /** Field name to the German label (without colon). */
  fieldLabels: Readonly<Record<string, string>>;
  /** Formats one value of `field`; the default shows primitives as text and `isActive` as status. */
  formatValue?: (field: string, value: HistoryValue) => string;
  /** Whole text of one change line when it does not read as "label: value" (e.g. "EAN hinzugefügt: …"). */
  formatLine?: (entry: HistoryEntry, change: HistoryChange) => string | undefined;
  /** The text of an event; the default is the shared `common.history.event.*` text. */
  eventLabel?: (event: HistoryEntry["event"]) => string;
}

export interface HistorySectionProps extends HistoryFormat {
  /** Newest first; rejects on failure. */
  loadHistory: () => Promise<HistoryEntry[]>;
  /** When it changes, the history is loaded again. */
  refreshKey?: string | number;
  /** Folded on opening (guidelines 3k); the history is still loaded with the page. */
  collapsible?: boolean;
}

type State =
  | { kind: "idle" }
  | { kind: "failed" }
  | { kind: "loaded"; entries: HistoryEntry[]; key: string | number | undefined };

function defaultFormatValue(field: string, value: HistoryValue): string {
  if (value === null) return "";
  if (field === "isActive") {
    return t(value === true ? "common.status.active" : "common.status.inactive");
  }
  return typeof value === "object" ? JSON.stringify(value) : String(value);
}

/**
 * Loads the history while `active`: on the first activation, again after a failure (`retry`) and
 * whenever `refreshKey` changes. An inactive history is never loaded.
 */
function useHistory(
  active: boolean,
  loadHistory: () => Promise<HistoryEntry[]>,
  refreshKey: string | number | undefined,
) {
  const [state, setState] = useState<State>({ kind: "idle" });
  const [attempt, setAttempt] = useState(0);
  const loadRef = useRef(loadHistory);
  // The refreshKey the currently shown entries were loaded for.
  const loadedFor = useRef<{ key: string | number | undefined } | null>(null);
  useEffect(() => {
    loadRef.current = loadHistory;
  });

  useEffect(() => {
    if (!active) return;
    if (loadedFor.current !== null && loadedFor.current.key === refreshKey) return;
    let cancelled = false;
    loadRef.current().then(
      (entries) => {
        if (cancelled) return;
        loadedFor.current = { key: refreshKey };
        setState({ kind: "loaded", entries, key: refreshKey });
      },
      () => {
        if (cancelled) return;
        loadedFor.current = null;
        setState({ kind: "failed" });
      },
    );
    return () => {
      cancelled = true;
    };
  }, [active, refreshKey, attempt]);

  const loading =
    active && state.kind !== "failed" && !(state.kind === "loaded" && state.key === refreshKey);
  return { state, loading, retry: () => setAttempt((n) => n + 1) };
}

function FieldLine({
  entry,
  change,
  format,
}: {
  entry: HistoryEntry;
  change: HistoryChange;
  format: HistoryFormat;
}) {
  const show = format.formatValue ?? defaultFormatValue;
  const whole = format.formatLine?.(entry, change);
  if (whole !== undefined) {
    return <div className={styles.line}>{whole}</div>;
  }
  const field = t("common.history.field.label", {
    field: format.fieldLabels[change.field] ?? change.field,
  });
  return (
    <div className={styles.line}>
      <span className={styles.field}>{field}</span>{" "}
      {entry.event === "Created" || entry.event === "Finalized" ? (
        <span className={styles.new}>{show(change.field, change.new)}</span>
      ) : (
        <>
          <span className={styles.old}>{show(change.field, change.old)}</span>{" "}
          <span className={styles.arrow}>{t("common.history.arrow")}</span>{" "}
          <span className={styles.new}>{show(change.field, change.new)}</span>
        </>
      )}
    </div>
  );
}

/**
 * The one shared renderer: one `<li>` per history entry (newest first). First line "date, time ·
 * event von name", then an optional "Ausgelöst durch: name" line for cascaded entries (text, not a
 * link), then one line per changed field inside the same `<li>`.
 */
export function HistoryList({
  entries,
  ...format
}: { entries: readonly HistoryEntry[] } & HistoryFormat) {
  return (
    <ol className={styles.list}>
      {entries.map((entry) => (
        <li key={entry.id} className={styles.entry}>
          <div className={styles.header}>
            <span>
              {t("common.history.entry.when", {
                date: formatDate(entry.occurredAt),
                time: formatTime(entry.occurredAt),
              })}
            </span>{" "}
            <span aria-hidden="true">{t("common.history.entry.separator")}</span>{" "}
            <span className={styles.event}>
              {format.eventLabel
                ? format.eventLabel(entry.event)
                : t(`common.history.event.${entry.event}`)}
            </span>{" "}
            <span>{t("common.history.entry.by", { name: entry.by })}</span>
          </div>
          {entry.causedBy && (
            <div className={styles.line}>
              {t("common.history.causedBy", { name: entry.causedBy.displayName })}
            </div>
          )}
          {entry.changes.map((change) => (
            <FieldLine key={change.field} entry={entry} change={change} format={format} />
          ))}
        </li>
      ))}
    </ol>
  );
}

/**
 * Details page: the history is loaded as soon as it is mounted. By default it is always shown (h2 + list); with `collapsible` it is a
 * collapsed section (guidelines 3k).
 */
export function HistorySection({
  loadHistory,
  refreshKey,
  collapsible = false,
  ...format
}: HistorySectionProps) {
  const headingId = useId();
  const { state, loading, retry } = useHistory(true, loadHistory, refreshKey);
  const content = (
    <>
      {loading && <p className={styles.status}>{t("loading")}</p>}
      {state.kind === "failed" && (
        <div className={styles.status}>
          <p>{t("common.history.loadFailed")}</p>
          <button type="button" onClick={retry}>
            {t("error.retry")}
          </button>
        </div>
      )}
      {state.kind === "loaded" && <HistoryList entries={state.entries} {...format} />}
    </>
  );
  if (collapsible) {
    return <Collapsible title={t("common.history.title")}>{content}</Collapsible>;
  }
  return (
    <section className={styles.section} aria-labelledby={headingId}>
      <h2 id={headingId} className={styles.sectionTitle}>
        {t("common.history.title")}
      </h2>
      {content}
    </section>
  );
}
