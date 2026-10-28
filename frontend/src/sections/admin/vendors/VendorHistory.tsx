import { useEffect, useId, useRef, useState } from "react";
import { t } from "../../../i18n/de";
import { formatCalculationFactor } from "./calculationFactor";
import { formatDate, formatTime } from "./formatStamp";
import styles from "./VendorHistory.module.css";

export interface HistoryChange {
  field: "name" | "calculationFactor" | "isActive";
  old: string | number | boolean | null;
  new: string | number | boolean | null;
}

/** Mirrors the OpenAPI schema VendorHistoryEntry. */
export interface HistoryEntry {
  id: number;
  event: "Created" | "Changed" | "Deactivated" | "Reactivated" | "Deleted";
  occurredAt: string;
  by: string;
  changes: HistoryChange[];
}

export interface Stamp {
  at: string;
  by?: string;
}

export interface VendorHistoryProps {
  /** Newest first; rejects on failure. */
  loadHistory: () => Promise<HistoryEntry[]>;
  /** When it changes, the history is loaded again. */
  refreshKey?: string | number;
}

type State =
  | { kind: "idle" }
  | { kind: "failed" }
  | { kind: "loaded"; entries: HistoryEntry[]; key: string | number | undefined };

function formatValue(field: HistoryChange["field"], value: HistoryChange["old"]): string {
  if (value === null) return "";
  if (field === "isActive") {
    return t(value === true ? "vendors.status.active" : "vendors.status.inactive");
  }
  if (field === "calculationFactor" && typeof value === "number") {
    return formatCalculationFactor(value);
  }
  return String(value);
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

function FieldLine({ entry, change }: { entry: HistoryEntry; change: HistoryChange }) {
  const field = t("vendors.history.field.label", {
    field: t(`vendors.history.field.${change.field}`),
  });
  return (
    <div className={styles.line}>
      <span className={styles.field}>{field}</span>{" "}
      {entry.event === "Created" ? (
        <span className={styles.new}>{formatValue(change.field, change.new)}</span>
      ) : (
        <>
          <span className={styles.old}>{formatValue(change.field, change.old)}</span>{" "}
          <span className={styles.arrow}>{t("vendors.history.arrow")}</span>{" "}
          <span className={styles.new}>{formatValue(change.field, change.new)}</span>
        </>
      )}
    </div>
  );
}

/**
 * The one shared renderer: one `<li>` per history entry (newest first). First line "date, time ·
 * event von name", then one line per changed field inside the same `<li>`.
 */
export function HistoryList({ entries }: { entries: readonly HistoryEntry[] }) {
  return (
    <ol className={styles.list}>
      {entries.map((entry) => (
        <li key={entry.id} className={styles.entry}>
          <div className={styles.header}>
            <span>
              {t("vendors.history.entry.when", {
                date: formatDate(entry.occurredAt),
                time: formatTime(entry.occurredAt),
              })}
            </span>{" "}
            <span aria-hidden="true">{t("vendors.history.entry.separator")}</span>{" "}
            <span className={styles.event}>{t(`vendors.history.event.${entry.event}`)}</span>{" "}
            <span>{t("vendors.history.entry.by", { name: entry.by })}</span>
          </div>
          {entry.changes.map((change) => (
            <FieldLine key={change.field} entry={entry} change={change} />
          ))}
        </li>
      ))}
    </ol>
  );
}

/** Details page: the history is always shown (h2 + list) and loaded as soon as it is mounted. */
export function VendorHistorySection({
  loadHistory,
  refreshKey,
}: Pick<VendorHistoryProps, "loadHistory" | "refreshKey">) {
  const headingId = useId();
  const { state, loading, retry } = useHistory(true, loadHistory, refreshKey);
  return (
    <section className={styles.section} aria-labelledby={headingId}>
      <h2 id={headingId} className={styles.sectionTitle}>
        {t("vendors.history.title")}
      </h2>
      {loading && <p className={styles.status}>{t("loading")}</p>}
      {state.kind === "failed" && (
        <div className={styles.status}>
          <p>{t("vendors.history.loadFailed")}</p>
          <button type="button" onClick={retry}>
            {t("error.retry")}
          </button>
        </div>
      )}
      {state.kind === "loaded" && <HistoryList entries={state.entries} />}
    </section>
  );
}
