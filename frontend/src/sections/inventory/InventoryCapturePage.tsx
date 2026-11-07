import { useCallback, useEffect, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import listStyles from "../../components/ListPage.module.css";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { Pagination } from "../articles/Pagination";
import { EntryTable } from "./EntryTable";
import { playError, playSuccess } from "./feedbackTones";
import { InventoryRunHeader } from "./InventoryRunHeader";
import { runName } from "./inventoryTexts";
import { ScanField } from "./ScanField";
import { useAutoMode } from "./useAutoMode";
import { useEntries } from "./useEntries";
import { useInventoryRun } from "./useInventoryRun";
import { useScanQueue, type ScanResult } from "./useScanQueue";
import { useStickyFocus } from "./useStickyFocus";
import styles from "./InventoryCapturePage.module.css";

/** The capture page (`/inventur/:id`, "Erfassung"): scan field, Automatikmodus, scan queue, feedback and the entries. */
export function InventoryCapturePage() {
  const { id = "" } = useParams();
  const { state, reload: reloadRun, replace } = useInventoryRun(id);
  const entries = useEntries(id);
  const { hasPermission } = useSession();
  const [autoMode, setAutoMode] = useAutoMode();
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  // A refusal `notOpen` turns the page read-only before the run is reloaded.
  const [closedLocally, setClosedLocally] = useState(false);
  const fieldRef = useRef<HTMLInputElement>(null);
  const { restoreFocus } = useStickyFocus(fieldRef);
  const countRef = useRef<HTMLParagraphElement>(null);
  const focusCount = useRef(false);

  const run = state.status === "ready" ? state.run : null;
  const title = run ? runName(run) : null;
  useEffect(() => {
    if (title) {
      document.title = `${title} – KILIAN`;
    }
  }, [title]);

  const { addSaved } = entries;
  const onResult = useCallback(
    (result: ScanResult) => {
      if (result.kind === "saved") {
        const { entry } = result;
        addSaved(entry);
        playSuccess();
        setMessage({
          tone: "success",
          text: t(
            entry.article.isActive
              ? "inventory.capture.scanned"
              : "inventory.capture.scannedInactive",
            {
              name: entry.article.name,
            },
          ),
        });
        return;
      }
      playError();
      if (result.code === "notOpen") {
        setClosedLocally(true);
        setMessage({ tone: "error", text: t("inventory.refusal.notOpen") });
      } else if (result.code === "noArticle") {
        setMessage({
          tone: "error",
          text: t("inventory.capture.noArticle", { ean: result.input }),
        });
      } else if (result.code === "invalidEan") {
        setMessage({
          tone: "error",
          text: t("inventory.capture.invalidEan", { input: result.input }),
        });
      } else {
        setMessage({ tone: "error", text: t("common.saveFailed") });
      }
    },
    [addSaved],
  );
  const onFailure = useCallback((input: string) => {
    playError();
    setMessage({ tone: "error", text: t("inventory.capture.scanFailed", { input }) });
  }, []);
  const { enqueue, pending } = useScanQueue({ runId: id, onResult, onFailure });

  // The scanner counts as a user gesture for audio; focus returns to the field after the page loads and after a message.
  const isOpen = run?.status === "open" && !closedLocally;
  const canCount = isOpen && hasPermission("inventory.count");
  useEffect(() => {
    if (canCount) {
      restoreFocus();
    }
  }, [canCount, restoreFocus, message]);

  useEffect(() => {
    if (focusCount.current && !entries.loading && entries.data) {
      focusCount.current = false;
      countRef.current?.focus();
      countRef.current?.scrollIntoView?.({ block: "start" });
    }
  }, [entries.data, entries.loading]);

  /** Manual mode (a later task): Enter opens the count dialog for a found article, the no-match dialog otherwise. */
  const onManualInput = useCallback((input: string) => {
    void input;
  }, []);

  const onSubmit = (input: string) => {
    if (autoMode) {
      enqueue(input);
    } else {
      onManualInput(input);
    }
  };

  if (state.status === "gone") {
    return (
      <section className={listStyles.page}>
        <h1>{t("inventory.capture.title")}</h1>
        <p>{t("inventory.evaluation.notOpen")}</p>
        <p>
          <Link to="/inventur" className={styles.link}>
            {t("inventory.evaluation.notOpen.link")}
          </Link>
        </p>
      </section>
    );
  }
  if (state.status === "error") {
    return (
      <section className={listStyles.page}>
        <h1>{t("inventory.capture.title")}</h1>
        <div className={listStyles.error}>
          <p>
            {state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })}
          </p>
          <button type="button" onClick={reloadRun}>
            {t("error.retry")}
          </button>
        </div>
      </section>
    );
  }

  const data = entries.data;
  const changePage = (page: number) => {
    focusCount.current = true;
    entries.setPage(page);
  };

  return (
    <section className={listStyles.page} aria-label={title ?? t("inventory.capture.title")}>
      {run ? (
        <InventoryRunHeader
          run={run}
          tab="capture"
          onChanged={replace}
          onReload={reloadRun}
          onMessage={setMessage}
        />
      ) : (
        <h1>{t("inventory.capture.title")}</h1>
      )}
      {run && !isOpen && (
        <p className={styles.note}>
          {t(run.status === "booked" ? "inventory.capture.booked" : "inventory.capture.closed")}
        </p>
      )}
      {canCount && (
        <>
          <div className={styles.scanRow}>
            <ScanField ref={fieldRef} onSubmit={onSubmit} />
            <div className={styles.auto}>
              <label className={styles.autoLabel}>
                <input
                  type="checkbox"
                  checked={autoMode}
                  onChange={(event) => setAutoMode(event.target.checked)}
                  aria-describedby="capture-auto-hint"
                />
                {t("inventory.capture.auto.label")}
              </label>
              <p id="capture-auto-hint" className={styles.hint}>
                {t("inventory.capture.auto.hint")}
              </p>
            </div>
          </div>
          <p className={styles.pending} aria-live="polite">
            {pending === 0
              ? ""
              : t(
                  pending === 1
                    ? "inventory.capture.pending.one"
                    : "inventory.capture.pending.other",
                  {
                    count: pending,
                  },
                )}
          </p>
        </>
      )}
      <div className={styles.entries}>
        <h2>{t("inventory.capture.entries.title")}</h2>
        {entries.error ? (
          <div className={listStyles.error}>
            <p>
              {entries.error.network
                ? t("error.network.body")
                : t("error.unexpected.body", { traceId: entries.error.traceId ?? "-" })}
            </p>
            <button type="button" onClick={entries.reload}>
              {t("error.retry")}
            </button>
          </div>
        ) : !data ? (
          <p>{t("loading")}</p>
        ) : (
          <>
            <p ref={countRef} tabIndex={-1} className={styles.count}>
              {t(
                data.matchCount === 1
                  ? "inventory.capture.entries.count.one"
                  : "inventory.capture.entries.count.other",
                { count: data.matchCount },
              )}
            </p>
            {data.items.length === 0 ? (
              <p>{t("inventory.capture.entries.empty")}</p>
            ) : (
              <EntryTable
                entries={data.items}
                newIds={entries.newIds}
                showActions={canCount}
                busy={entries.loading}
              />
            )}
            <Pagination page={data.page} pageCount={data.pageCount} onPageChange={changePage} />
          </>
        )}
      </div>
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
