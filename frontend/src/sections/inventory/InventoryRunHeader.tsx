import { useCallback, useId, useState } from "react";
import { Link, useNavigate } from "react-router";
import { ConfirmDialog, type ConfirmTone } from "../../components/ConfirmDialog";
import detailsStyles from "../../components/DetailsPage.module.css";
import {
  ArrowLeftIcon,
  PauseCircleIcon,
  PencilIcon,
  RotateCcwIcon,
  TrashIcon,
} from "../../components/Icons";
import backStyles from "../../components/BackLink.module.css";
import type { StatusMessage } from "../../components/StatusBar";
import { formatDate, formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { InventoryRunDialog } from "./InventoryRunDialog";
import { formatCalendarDate, runName, statusLabel, statusTone } from "./inventoryTexts";
import {
  isClosableToday,
  refusalText,
  writeRun,
  useInventoryApi,
  type RunInput,
  type RunWriteResult,
} from "./runApi";
import type { InventoryRunDetails } from "./types";
import { useStockLocations } from "./useInventoryRuns";
import styles from "./InventoryRunHeader.module.css";
import { Badge } from "../../components/Badge";

type Action = "close" | "reopen" | "delete";

export interface InventoryRunHeaderProps {
  run: InventoryRunDetails;
  /** The tab of the page: the capture page or the evaluation. */
  tab: "capture" | "evaluation";
  /** A save, close or reopen went through: the run as the server answered (new ETag and status). */
  onChanged: (run: InventoryRunDetails) => void;
  /** 412: the run changed elsewhere; the page reads it again. */
  onReload: () => void;
  /** The result of an action, for the page's status bar. */
  onMessage: (message: StatusMessage) => void;
}

/**
 * Header of both run pages: back link, title with the status badge, the Stichtag line, the tabs Erfassung and
 * Auswertung, and for Admins the actions Bearbeiten, Schließen / Wieder öffnen and Löschen (research R1, section 3h).
 */
export function InventoryRunHeader({
  run,
  tab,
  onChanged,
  onReload,
  onMessage,
}: InventoryRunHeaderProps) {
  const api = useInventoryApi();
  const navigate = useNavigate();
  const { hasPermission } = useSession();
  const canManage = hasPermission("inventory.manage");
  const locations = useStockLocations(canManage);
  const [editing, setEditing] = useState(false);
  const [pending, setPending] = useState<Action | null>(null);
  const hintId = useId();
  const name = runName(run);
  const base = `/api/inventory-runs/${encodeURIComponent(run.id)}`;
  // Closing is decided by the server's first closable day; on the evaluation page the actions live in its own row.
  const closable = isClosableToday(run.closableFrom);
  const closeHint = t("inventory.refusal.tooEarly", {
    date: formatCalendarDate(run.closableFrom),
  });
  const onCapture = tab === "capture";

  const loadRun = useCallback(
    (id: string) =>
      api.getJson<InventoryRunDetails>(`/api/inventory-runs/${encodeURIComponent(id)}`),
    [api],
  );

  /** The edit dialog's save: a changed run replaces the page's copy; a 412 makes the page read it again. */
  const saveEdit = async (input: RunInput, etag?: string): Promise<RunWriteResult> => {
    const result = await writeRun(api, "PUT", base, input, etag);
    if (result.kind === "saved") {
      if (result.run) onChanged(result.run);
      else onReload();
    } else if (result.kind === "conflict") {
      onReload();
    }
    return result;
  };

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const result =
      pending === "close"
        ? await writeRun(api, "POST", `${base}/close`, undefined, run.etag)
        : pending === "reopen"
          ? await writeRun(api, "POST", `${base}/reopen`, undefined, run.etag)
          : await writeRun(api, "DELETE", base, undefined, run.etag);
    if (result.kind === "failed") {
      return true;
    }
    if (result.kind === "saved") {
      if (pending === "delete") {
        navigate("/inventur", {
          state: { statusMessage: { tone: "success", text: t("inventory.deleted", { name }) } },
        });
        return false;
      }
      if (result.run) onChanged(result.run);
      else onReload();
      onMessage({
        tone: "success",
        text: t(pending === "close" ? "inventory.closed" : "inventory.reopened", { name }),
      });
    } else if (result.kind === "refused") {
      onMessage({ tone: "error", text: refusalText(result.error) });
    } else if (result.kind === "conflict") {
      onMessage({ tone: "warning", text: t("inventory.conflict") });
      onReload();
    } else if (result.kind === "gone") {
      navigate("/inventur", {
        state: { statusMessage: { tone: "error", text: t("inventory.gone") } },
      });
      return false;
    } else {
      onMessage({ tone: "error", text: t("common.saveFailed") });
    }
    setPending(null);
    return false;
  };

  const confirmTexts: Record<
    Action,
    { title: string; body: string; label: string; tone: ConfirmTone }
  > = {
    close: {
      title: t("inventory.close.title", { name }),
      body: t("inventory.close.body"),
      label: t("inventory.close.confirm"),
      tone: "accent",
    },
    reopen: {
      title: t("inventory.reopen.title", { name }),
      body: t("inventory.reopen.body"),
      label: t("inventory.reopen.confirm"),
      tone: "success",
    },
    delete: {
      title: t("inventory.delete.title", { name }),
      body: t("inventory.delete.body"),
      label: t("inventory.delete.confirm"),
      tone: "danger",
    },
  };
  const texts = pending ? confirmTexts[pending] : null;

  const stamp = run.cutoffPassed
    ? t("inventory.header.stampFixed", { date: formatCalendarDate(run.inventoryDate) })
    : t("inventory.header.stampCurrent", { date: formatCalendarDate(run.inventoryDate) });

  return (
    <header className={styles.header}>
      <Link to="/inventur" className={backStyles.back}>
        <ArrowLeftIcon size={20} />
        <span>{t("inventory.back")}</span>
      </Link>
      <div className={detailsStyles.titleRow}>
        <div className={styles.titleLine}>
          <h1 className={detailsStyles.title}>{name}</h1>
          <Badge tone={statusTone(run.status)}>{statusLabel(run.status)}</Badge>
        </div>
        {canManage && (
          <div className={styles.actions}>
            {run.status !== "booked" && (
              <button
                type="button"
                tabIndex={0}
                className={styles.action}
                onClick={() => setEditing(true)}
              >
                <PencilIcon size={20} />
                <span>{t("inventory.header.edit")}</span>
              </button>
            )}
            {onCapture && run.status === "open" && (
              <button
                type="button"
                tabIndex={0}
                className={styles.action}
                data-tone="accent"
                aria-disabled={closable ? undefined : "true"}
                aria-describedby={closable ? undefined : hintId}
                onClick={closable ? () => setPending("close") : undefined}
              >
                <PauseCircleIcon size={20} />
                <span>{t("inventory.header.close")}</span>
              </button>
            )}
            {onCapture && run.status === "closed" && (
              <button
                type="button"
                tabIndex={0}
                className={styles.action}
                data-tone="success"
                onClick={() => setPending("reopen")}
              >
                <RotateCcwIcon size={20} />
                <span>{t("inventory.header.reopen")}</span>
              </button>
            )}
            {!run.hasEntries && run.status !== "booked" && (
              <button
                type="button"
                tabIndex={0}
                className={styles.action}
                data-tone="danger"
                onClick={() => setPending("delete")}
              >
                <TrashIcon size={20} />
                <span>{t("inventory.header.delete")}</span>
              </button>
            )}
          </div>
        )}
      </div>
      {canManage && onCapture && run.status === "open" && !closable && (
        <p id={hintId} className={styles.hint}>
          {closeHint}
        </p>
      )}
      <p className={styles.stamp}>{stamp}</p>
      {run.status === "booked" && run.booked && (
        <p className={styles.stamp}>
          {run.booked.by
            ? t("inventory.header.bookedBy", {
                date: formatDate(run.booked.at),
                name: run.booked.by,
              })
            : t("inventory.header.booked", { date: formatDate(run.booked.at) })}
          {onCapture && run.movement?.effectiveAt && (
            <>
              {" · "}
              <Link to={`/start/lagerbewegungen/${encodeURIComponent(run.movement.id)}`}>
                {t("inventory.header.correction", {
                  date: formatDate(run.movement.effectiveAt),
                  time: formatTime(run.movement.effectiveAt),
                })}
              </Link>
            </>
          )}
        </p>
      )}
      <nav aria-label={t("inventory.tabs.label")}>
        <ul className={styles.tabs}>
          <li>
            <Link
              to={`/inventur/${encodeURIComponent(run.id)}`}
              className={styles.tab}
              aria-current={tab === "capture" ? "page" : undefined}
            >
              {t("inventory.tab.capture")}
            </Link>
          </li>
          <li>
            <Link
              to={`/inventur/${encodeURIComponent(run.id)}/auswertung`}
              className={styles.tab}
              aria-current={tab === "evaluation" ? "page" : undefined}
            >
              {t("inventory.tab.evaluation")}
            </Link>
          </li>
        </ul>
      </nav>
      {canManage && (
        <>
          <InventoryRunDialog
            open={editing}
            mode="edit"
            runId={run.id}
            loadRun={loadRun}
            locations={locations}
            onClose={() => setEditing(false)}
            onSubmit={saveEdit}
          />
          <ConfirmDialog
            open={pending !== null}
            title={texts?.title ?? ""}
            body={texts?.body ?? ""}
            confirmLabel={texts?.label ?? ""}
            tone={texts?.tone ?? "neutral"}
            onCancel={() => setPending(null)}
            onConfirm={confirmPending}
          />
        </>
      )}
    </header>
  );
}
