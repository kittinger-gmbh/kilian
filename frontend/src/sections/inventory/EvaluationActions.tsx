import { useId, useState } from "react";
import { Link } from "react-router";
import { ConfirmDialog } from "../../components/ConfirmDialog";
import { formatDate, formatTime } from "../../components/formatStamp";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { BookingDialog, type BookingOutcome } from "./BookingDialog";
import { formatCalendarDate, runName } from "./inventoryTexts";
import { ReopenDialog } from "./ReopenDialog";
import {
  isClosableToday,
  refusalText,
  useInventoryApi,
  writeRun,
  type RunWriteResult,
} from "./runApi";
import type { BookingPreview, InventoryRunDetails, RevaluationPreview } from "./types";
import styles from "./EvaluationActions.module.css";

export interface EvaluationActionsProps {
  run: InventoryRunDetails;
  /** A close, reopen or booking went through: the run as the server answered (new ETag and status). */
  onChanged: (run: InventoryRunDetails) => void;
  /** 412 or a refused run: the page reads the run again. */
  onReload: () => void;
  /** The evaluation reads again after every action (the figures and the booked columns change). */
  onRefreshEvaluation: () => void;
  /** The result of an action, for the page's status bar. */
  onMessage: (message: StatusMessage) => void;
}

/**
 * The actions of the evaluation page: close (open run), reopen and "Differenzen ausbuchen" (closed run), and the link to
 * the correction of a booked run. Everyone sees the correction link; only Admins see the actions.
 */
export function EvaluationActions({
  run,
  onChanged,
  onReload,
  onRefreshEvaluation,
  onMessage,
}: EvaluationActionsProps) {
  const api = useInventoryApi();
  const { hasPermission } = useSession();
  const canManage = hasPermission("inventory.manage");
  const hintId = useId();
  const [closing, setClosing] = useState(false);
  const [reopening, setReopening] = useState<RevaluationPreview | null>(null);
  const [booking, setBooking] = useState<BookingPreview | null>(null);
  const name = runName(run);
  const base = `/api/inventory-runs/${encodeURIComponent(run.id)}`;
  const closable = isClosableToday(run.closableFrom);

  /** Maps a finished write to the page: the run replaces the copy, the message is reported, the figures read again. */
  const settle = (result: RunWriteResult, success?: string) => {
    if (result.kind === "saved") {
      if (result.run) onChanged(result.run);
      else onReload();
      if (success) onMessage({ tone: "success", text: success });
      onRefreshEvaluation();
    } else if (result.kind === "refused") {
      onMessage({ tone: "error", text: refusalText(result.error, run.location.name) });
      onReload();
    } else if (result.kind === "conflict") {
      onMessage({ tone: "warning", text: t("inventory.conflict") });
      onReload();
    } else {
      onMessage({ tone: "error", text: t("common.saveFailed") });
      onReload();
    }
  };

  const loadPreview = async <T,>(path: string): Promise<T | null> => {
    try {
      return await api.getJson<T>(`${base}${path}`);
    } catch {
      onMessage({ tone: "error", text: t("inventory.loadPreviewFailed") });
      return null;
    }
  };

  /** "Inventur schließen": resolves `true` when the dialog must stay open (network failure). */
  const closeRun = async (): Promise<boolean> => {
    const result = await writeRun(api, "POST", `${base}/close`, undefined, run.etag);
    if (result.kind === "failed") {
      return true;
    }
    setClosing(false);
    settle(result, t("inventory.closed", { name }));
    return false;
  };

  /** "Wieder öffnen": the revaluation preview is read first, so the dialog opens with its warning. */
  const openReopen = async () => {
    const preview = await loadPreview<RevaluationPreview>("/revaluation");
    if (preview) setReopening(preview);
  };

  const reopenRun = async () => {
    const result = await writeRun(api, "POST", `${base}/reopen`, undefined, run.etag);
    if (result.kind === "failed") {
      // The dialog shows its failure message and stays open.
      throw new Error("reopen failed");
    }
    setReopening(null);
    settle(result, t("inventory.reopened", { name }));
  };

  /** "Differenzen ausbuchen": the preview is read first; a changed booking answers with the new numbers. */
  const openBooking = async () => {
    const preview = await loadPreview<BookingPreview>("/booking-preview");
    if (preview) setBooking(preview);
  };

  const bookRun = async (): Promise<BookingOutcome> => {
    const expected = booking;
    if (!expected) {
      return { kind: "failed" };
    }
    const result = await writeRun(
      api,
      "POST",
      `${base}/book`,
      { expectedArticleCount: expected.articleCount, expectedValueChange: expected.valueChange },
      run.etag,
    );
    if (result.kind === "failed") {
      return { kind: "failed" };
    }
    if (
      result.kind === "refused" &&
      result.error.code === "bookingChanged" &&
      result.error.preview
    ) {
      setBooking(result.error.preview);
      return { kind: "changed", preview: result.error.preview };
    }
    if (result.kind === "saved") {
      setBooking(null);
      settle(result, t("inventory.book.done", { count: expected.articleCount }));
      return { kind: "booked" };
    }
    setBooking(null);
    settle(result);
    return { kind: "failed" };
  };

  return (
    <div className={styles.bar} role="group" aria-label={t("inventory.evaluation.actions")}>
      {canManage && run.status === "open" && (
        <button
          type="button"
          tabIndex={0}
          className={styles.action}
          data-tone="accent"
          aria-disabled={closable ? undefined : "true"}
          aria-describedby={closable ? undefined : hintId}
          onClick={closable ? () => setClosing(true) : undefined}
        >
          {t("inventory.evaluation.action.close")}
        </button>
      )}
      {canManage && run.status === "closed" && (
        <button
          type="button"
          tabIndex={0}
          className={styles.action}
          data-tone="success"
          onClick={() => void openReopen()}
        >
          {t("inventory.evaluation.action.reopen")}
        </button>
      )}
      {canManage && run.status === "closed" && (
        <button
          type="button"
          tabIndex={0}
          className={styles.action}
          onClick={() => void openBooking()}
        >
          {t("inventory.evaluation.action.book")}
        </button>
      )}
      {run.status === "booked" && run.movement?.effectiveAt && (
        <Link
          to={`/start/lagerbewegungen/${encodeURIComponent(run.movement.id)}`}
          className={styles.link}
        >
          {t("inventory.header.correction", {
            date: formatDate(run.movement.effectiveAt),
            time: formatTime(run.movement.effectiveAt),
          })}
        </Link>
      )}
      {canManage && run.status === "open" && !closable && (
        <p id={hintId} className={styles.hint}>
          {t("inventory.refusal.tooEarly", { date: formatCalendarDate(run.closableFrom) })}
        </p>
      )}
      {canManage && (
        <ConfirmDialog
          open={closing}
          title={t("inventory.close.title", { name })}
          body={t("inventory.close.body")}
          confirmLabel={t("inventory.close.confirm")}
          tone="accent"
          onCancel={() => setClosing(false)}
          onConfirm={closeRun}
        />
      )}
      {canManage && reopening && (
        <ReopenDialog
          run={run}
          preview={reopening}
          onCancel={() => setReopening(null)}
          onConfirm={reopenRun}
        />
      )}
      {canManage && booking && (
        <BookingDialog
          run={run}
          preview={booking}
          onCancel={() => setBooking(null)}
          onConfirm={bookRun}
        />
      )}
    </div>
  );
}
