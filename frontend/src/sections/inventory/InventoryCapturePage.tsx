import { useCallback, useEffect, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { PencilIcon, SlidersIcon, TrashIcon } from "../../components/Icons";
import { RowActionButton } from "../../components/RowActionButton";
import type { CameraSessionHandle } from "../../components/camera/CameraScanButton";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import listStyles from "../../components/ListPage.module.css";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { Pagination } from "../../components/Pagination";
import { ArticleSearchDialog } from "../articles/ArticleSearchDialog";
import type { Article } from "../articles/types";
import {
  ConflictError,
  NetworkError,
  NotFoundError,
  PreconditionFailedError,
  type ApiClient,
} from "../../api/client";
import { formatQuantity } from "../../lib/formatQuantity";
import { CountDialog, type CountInput, type CountSaveResult } from "./CountDialog";
import { EntryTable } from "./EntryTable";
import { playError, playSuccess } from "../../components/camera/feedbackTones";
import { InventoryRunHeader } from "./InventoryRunHeader";
import { runName } from "./inventoryTexts";
import { NoMatchDialog } from "./NoMatchDialog";
import { useInventoryApi } from "./runApi";
import { ScanField } from "./ScanField";
import { useAutoMode } from "./useAutoMode";
import { useEntries } from "./useEntries";
import { useInventoryRun } from "./useInventoryRun";
import { useScanQueue, type ScanResult } from "./useScanQueue";
import { useStickyFocus } from "./useStickyFocus";
import type {
  InventoryArticle,
  InventoryEntry,
  InventoryEntryCreate,
  InventoryEntryInput,
  InventoryEntrySaved,
} from "./types";
import styles from "./InventoryCapturePage.module.css";
import { ViewState } from "../../components/ViewState";

/**
 * The manual mode's dialog: none, the count of a found article, the no-match dialog, the advanced search, the count of
 * an existing entry (edit, with the article read by id) or the confirmation of its deletion.
 */
type Manual =
  | { step: "idle" }
  | { step: "count"; article: InventoryArticle }
  | { step: "noMatch"; kind: "ean" | "text"; input: string }
  | { step: "search"; initial: { name?: string; ean?: string } }
  | { step: "edit"; article: InventoryArticle; entry: InventoryEntry }
  | { step: "delete"; entry: InventoryEntry };

type Lookup =
  | { kind: "found"; article: InventoryArticle }
  | { kind: "miss"; code: "noArticle" | "invalidEan"; ean?: string }
  | { kind: "failed"; network: boolean };

/** `GET …/lookup` with one of `ean` or `articleId`; a 422 miss is an answer, not a failure. */
async function lookupArticle(api: ApiClient, runId: string, query: string): Promise<Lookup> {
  try {
    const article = await api.getJson<InventoryArticle>(
      `/api/inventory-runs/${encodeURIComponent(runId)}/lookup?${query}`,
    );
    return { kind: "found", article };
  } catch (error) {
    if (
      error instanceof ConflictError &&
      (error.code === "noArticle" || error.code === "invalidEan")
    ) {
      return { kind: "miss", code: error.code, ean: error.ean };
    }
    return { kind: "failed", network: error instanceof NetworkError };
  }
}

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

  // Manual mode: Enter looks the input up; a found article opens the count dialog, anything else the no-match dialog.
  const api = useInventoryApi();
  const [manual, setManual] = useState<Manual>({ step: "idle" });
  const closeManual = useCallback(() => setManual({ step: "idle" }), []);
  const canRemember = hasPermission("articles.edit");
  // Focus returns to the scanner field whenever a dialog closes (research R10).
  useEffect(() => {
    if (manual.step === "idle") {
      restoreFocus();
    }
  }, [manual.step, restoreFocus]);

  const applyLookup = (lookup: Lookup, input: string) => {
    if (lookup.kind === "found") {
      setManual({ step: "count", article: lookup.article });
      return;
    }
    playError();
    if (lookup.kind === "miss") {
      setManual(
        lookup.code === "invalidEan"
          ? { step: "noMatch", kind: "text", input }
          : { step: "noMatch", kind: "ean", input: lookup.ean ?? input },
      );
      return;
    }
    cameraSession.current = false;
    setMessage({
      tone: "error",
      text: lookup.network ? t("error.network.body") : t("inventory.capture.lookupFailed"),
    });
  };

  const onManualInput = (input: string) => {
    void lookupArticle(api, id, `ean=${encodeURIComponent(input)}`).then((lookup) =>
      applyLookup(lookup, input),
    );
  };

  /** "Auswählen" in the advanced search: the picked article is looked up by its id and counted. */
  const onPick = (article: Article) => {
    setManual({ step: "idle" });
    void lookupArticle(api, id, `articleId=${encodeURIComponent(article.id)}`).then((lookup) =>
      applyLookup(lookup, article.name),
    );
  };

  /**
   * A refused or failed entry write: a stale article stays in the count dialog with its current valuation; a changed or
   * gone entry or run closes the dialog and the page reads them again; a closed run turns the page read-only.
   */
  const entryWriteFailed = (error: unknown): CountSaveResult => {
    if (
      error instanceof PreconditionFailedError &&
      error.refusal === "articleChanged" &&
      error.current
    ) {
      const current = error.current as InventoryArticle;
      setManual((step) =>
        step.step === "count" || step.step === "edit" ? { ...step, article: current } : step,
      );
      return { kind: "articleChanged", article: current };
    }
    if (error instanceof PreconditionFailedError || error instanceof NotFoundError) {
      setManual({ step: "idle" });
      setMessage({ tone: "warning", text: t("inventory.conflict") });
      reloadRun();
      entries.reload();
      return { kind: "failed" };
    }
    if (error instanceof ConflictError && error.code === "notOpen") {
      setClosedLocally(true);
      setManual({ step: "idle" });
      setMessage({ tone: "error", text: t("inventory.refusal.notOpen") });
    }
    return { kind: "failed" };
  };

  const saveCount = async (
    article: InventoryArticle,
    input: CountInput,
  ): Promise<CountSaveResult> => {
    const body: InventoryEntryCreate = {
      id: crypto.randomUUID(),
      articleId: article.id,
      quantity: input.quantity,
      valuation: input.valuation,
      rememberValuation: input.rememberValuation,
      articleEtag: article.etag,
    };
    try {
      const { data } = await api.send<InventoryEntrySaved>(
        "POST",
        `/api/inventory-runs/${encodeURIComponent(id)}/entries`,
        { body },
      );
      if (!data) {
        return { kind: "failed" };
      }
      addSaved(data);
      if (data.revaluedCount > 0) {
        // Remembering the valuation revalued other rows: read the list again so they show the new value.
        entries.reload();
      }
      return { kind: "saved", revaluedCount: data.revaluedCount };
    } catch (error) {
      return entryWriteFailed(error);
    }
  };

  const entryUrl = (entry: InventoryEntry) =>
    `/api/inventory-runs/${encodeURIComponent(id)}/entries/${encodeURIComponent(entry.id)}`;

  /** Edit mode: `PUT` with the entry's ETag; the list is read again so the row shows the new values. */
  const saveEdit = async (
    entry: InventoryEntry,
    article: InventoryArticle,
    input: CountInput,
  ): Promise<CountSaveResult> => {
    const body: InventoryEntryInput = {
      quantity: input.quantity,
      valuation: input.valuation,
      rememberValuation: input.rememberValuation,
      articleEtag: article.etag,
    };
    try {
      const { data } = await api.send<InventoryEntrySaved>("PUT", entryUrl(entry), {
        body,
        etag: entry.etag,
      });
      if (!data) {
        return { kind: "failed" };
      }
      entries.reload();
      return { kind: "saved", revaluedCount: data.revaluedCount };
    } catch (error) {
      return entryWriteFailed(error);
    }
  };

  /** Runs after the confirmation; resolves `true` when the request failed and the dialog stays open (retry possible). */
  const confirmDelete = async (entry: InventoryEntry): Promise<boolean> => {
    try {
      await api.send("DELETE", entryUrl(entry), { etag: entry.etag });
    } catch (error) {
      if (
        error instanceof PreconditionFailedError ||
        error instanceof NotFoundError ||
        (error instanceof ConflictError && error.code === "notOpen")
      ) {
        entryWriteFailed(error);
        return false;
      }
      return true;
    }
    setManual({ step: "idle" });
    setMessage({
      tone: "success",
      text: t("inventory.capture.deleted", {
        name: entry.article.name,
        count: formatQuantity(entry.quantity),
      }),
    });
    entries.reload();
    return false;
  };

  /** The edit action: the article is read by id (`GET …/lookup?articleId=`), then the count dialog opens with the entry. */
  const startEdit = (entry: InventoryEntry) => {
    void lookupArticle(api, id, `articleId=${encodeURIComponent(entry.article.id)}`).then(
      (lookup) => {
        if (lookup.kind === "found") {
          setManual({ step: "edit", article: lookup.article, entry });
          return;
        }
        setMessage({
          tone: "error",
          text:
            lookup.kind === "failed" && lookup.network
              ? t("error.network.body")
              : t("inventory.capture.lookupFailed"),
        });
      },
    );
  };

  const renderEntryActions = (entry: InventoryEntry) => (
    <>
      <RowActionButton
        tone="info"
        icon={<PencilIcon />}
        label={t("inventory.capture.edit", { name: entry.article.name })}
        onClick={() => startEdit(entry)}
      />
      <RowActionButton
        tone="danger"
        icon={<TrashIcon />}
        label={t("inventory.capture.delete", { name: entry.article.name })}
        onClick={() => setManual({ step: "delete", entry })}
      />
    </>
  );

  const onSubmit = (input: string, done?: (saved: boolean) => void) => {
    if (autoMode) {
      enqueue(input, done);
    } else {
      onManualInput(input);
    }
  };

  // Camera, manual mode (research R17): a code closes the camera and the count dialog follows; after a saved entry the camera
  // opens again. Cancelling a dialog or closing the camera by hand ends this session.
  const cameraSession = useRef(false);
  const cameraHandle = useRef<CameraSessionHandle | null>(null);
  const onCameraCode = (digits: string): Promise<boolean> | void => {
    cameraSession.current = !autoMode;
    if (!autoMode) {
      onSubmit(digits);
      return;
    }
    // Automatikmodus: the frame waits for this scan's queue result.
    return new Promise<boolean>((resolve) => onSubmit(digits, resolve));
  };
  const onCameraClose = (reason?: "code" | "user") => {
    if (reason === "user") {
      cameraSession.current = false;
      restoreFocus();
    }
  };
  const endCameraSession = () => {
    cameraSession.current = false;
    closeManual();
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
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={reloadRun}
        />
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
            <ScanField
              ref={fieldRef}
              onSubmit={onSubmit}
              camera={{
                mode: autoMode ? "continuous" : "session",
                onCode: onCameraCode,
                onClose: onCameraClose,
                sessionRef: cameraHandle,
                feedback: false,
              }}
            />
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
          <ViewState
            kind="error"
            text={
              entries.error.network
                ? t("error.network.body")
                : t("error.unexpected.body", { traceId: entries.error.traceId ?? "-" })
            }
            onRetry={entries.reload}
          />
        ) : !data ? (
          <ViewState kind="loading" />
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
              <ViewState
                kind="empty"
                icon={SlidersIcon}
                text={t("inventory.capture.entries.empty")}
              />
            ) : (
              <EntryTable
                entries={data.items}
                newIds={entries.newIds}
                showActions={canCount}
                renderActions={renderEntryActions}
                busy={entries.loading}
              />
            )}
            <Pagination page={data.page} pageCount={data.pageCount} onPageChange={changePage} />
          </>
        )}
      </div>
      {manual.step === "count" && (
        <CountDialog
          article={manual.article}
          canRemember={canRemember}
          onSave={(input) => saveCount(manual.article, input)}
          onSaved={(text) => {
            setMessage({ tone: "success", text });
            closeManual();
            if (cameraSession.current) {
              cameraHandle.current?.resume();
            }
          }}
          onCancel={endCameraSession}
        />
      )}
      {manual.step === "noMatch" && (
        <NoMatchDialog
          kind={manual.kind}
          input={manual.input}
          onAdvancedSearch={() =>
            setManual({
              step: "search",
              initial: manual.kind === "ean" ? { ean: manual.input } : { name: manual.input },
            })
          }
          onCancel={endCameraSession}
        />
      )}
      {manual.step === "search" && (
        <ArticleSearchDialog initial={manual.initial} onPick={onPick} onClose={endCameraSession} />
      )}
      {manual.step === "edit" && (
        <CountDialog
          article={manual.article}
          initial={{
            quantity: manual.entry.quantity,
            valuation: manual.entry.valuation,
            isValuationAdjusted: manual.entry.isValuationAdjusted,
          }}
          canRemember={canRemember}
          onSave={(input) => saveEdit(manual.entry, manual.article, input)}
          onSaved={(text) => {
            setMessage({ tone: "success", text });
            closeManual();
          }}
          onCancel={closeManual}
        />
      )}
      <ConfirmDialog
        open={manual.step === "delete"}
        title={
          manual.step === "delete"
            ? t("inventory.capture.delete.title", {
                name: manual.entry.article.name,
                count: formatQuantity(manual.entry.quantity),
              })
            : ""
        }
        body={t("inventory.capture.delete.body")}
        confirmLabel={t("inventory.delete.confirm")}
        tone="danger"
        onCancel={closeManual}
        onConfirm={() =>
          manual.step === "delete" ? confirmDelete(manual.entry) : Promise.resolve(false)
        }
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
