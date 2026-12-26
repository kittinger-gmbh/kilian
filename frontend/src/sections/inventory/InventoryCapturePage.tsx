import { useCallback, useEffect, useRef, useState } from "react";
import { Link, useParams } from "react-router";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { PencilIcon, TrashIcon } from "../../components/Icons";
import { RowActionButton } from "../../components/RowActionButton";
import type { CameraSessionHandle } from "../../components/camera/CameraScanButton";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import listStyles from "../../components/ListPage.module.css";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { ArticleSearchDialog } from "../articles/ArticleSearchDialog";
import { formatQuantity } from "../../lib/formatQuantity";
import { CountDialog } from "./CountDialog";
import { playError, playSuccess } from "../../components/camera/feedbackTones";
import { EntriesPanel } from "./EntriesPanel";
import { InventoryRunHeader } from "./InventoryRunHeader";
import { runName } from "./inventoryTexts";
import { NoMatchDialog } from "./NoMatchDialog";
import { ScanField } from "./ScanField";
import { useAutoMode } from "./useAutoMode";
import { useEntries } from "./useEntries";
import { useInventoryRun } from "./useInventoryRun";
import { useManualCapture } from "./useManualCapture";
import { useScanQueue, type ScanResult } from "./useScanQueue";
import { useStickyFocus } from "./useStickyFocus";
import type { InventoryEntry } from "./types";
import styles from "./InventoryCapturePage.module.css";
import { ViewState } from "../../components/ViewState";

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
      } else if (result.code === "commissionArticle") {
        setMessage({
          tone: "error",
          text: t("inventory.refusal.commission", { name: result.articleName ?? "" }),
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
  const cameraSessionRef = useRef(false);
  const canRemember = hasPermission("articles.edit");
  const {
    manual,
    setManual,
    closeManual,
    onManualInput,
    onPick,
    saveCount,
    saveEdit,
    confirmDelete,
    startEdit,
  } = useManualCapture({
    runId: id,
    entries,
    reloadRun,
    setMessage,
    setClosedLocally,
    restoreFocus,
    cameraSessionRef,
  });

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
  const cameraHandle = useRef<CameraSessionHandle | null>(null);
  const onCameraCode = (digits: string): Promise<boolean> | void => {
    cameraSessionRef.current = !autoMode;
    if (!autoMode) {
      onSubmit(digits);
      return;
    }
    // Automatikmodus: the frame waits for this scan's queue result.
    return new Promise<boolean>((resolve) => onSubmit(digits, resolve));
  };
  const onCameraClose = (reason?: "code" | "user") => {
    if (reason === "user") {
      cameraSessionRef.current = false;
      restoreFocus();
    }
  };
  const endCameraSession = () => {
    cameraSessionRef.current = false;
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
      <EntriesPanel
        entries={entries}
        showActions={canCount}
        renderActions={renderEntryActions}
        countRef={countRef}
        onPageChange={changePage}
      />
      {manual.step === "count" && (
        <CountDialog
          article={manual.article}
          canRemember={canRemember}
          onSave={(input) => saveCount(manual.article, input)}
          onSaved={(text) => {
            setMessage({ tone: "success", text });
            closeManual();
            if (cameraSessionRef.current) {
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
