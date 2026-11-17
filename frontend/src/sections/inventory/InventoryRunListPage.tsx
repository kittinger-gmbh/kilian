import { useEffect, useId, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { ConfirmDialog, type ConfirmTone } from "../../components/ConfirmDialog";
import {
  EyeIcon,
  PauseCircleIcon,
  PencilIcon,
  PlusIcon,
  RotateCcwIcon,
  SlidersIcon,
} from "../../components/Icons";
import listStyles from "../../components/ListPage.module.css";
import rowStyles from "../../components/RowActionButton.module.css";
import tableStyles from "../../components/ListTable.module.css";
import toolbarStyles from "../../components/ListToolbar.module.css";
import { RowActionButton } from "../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { formatEuro } from "../articles/formatEuro";
import { InventoryRunDialog } from "./InventoryRunDialog";
import { formatCalendarDate, runName, statusLabel } from "./inventoryTexts";
import { isClosableToday, refusalText, type RunInput, type RunWriteResult } from "./runApi";
import type { InventoryRun } from "./types";
import { useInventoryRuns, useStockLocations } from "./useInventoryRuns";
import styles from "./InventoryRunListPage.module.css";
import { ViewState } from "../../components/ViewState";

type Pending = { kind: "close" | "reopen"; run: InventoryRun };

/** The run list ("Inventuren"): Admins create runs and close or reopen them; Users see the open runs. */
export function InventoryRunListPage() {
  const { hasPermission } = useSession();
  const canManage = hasPermission("inventory.manage");
  const { state, reload, create, close, reopen } = useInventoryRuns();
  const locations = useStockLocations(canManage);
  const navigate = useNavigate();
  const location = useLocation();
  const headingId = useId();
  const [adding, setAdding] = useState(false);
  const [pending, setPending] = useState<Pending | null>(null);
  // A message handed over by the run header (after deleting a run) is shown once.
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  useEffect(() => {
    if ((location.state as { statusMessage?: StatusMessage } | null)?.statusMessage) {
      navigate(location.pathname, { replace: true, state: null });
    }
  }, [location, navigate]);

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (!pending) {
      return false;
    }
    const { kind, run } = pending;
    const result = kind === "close" ? await close(run) : await reopen(run);
    if (result.kind === "failed") {
      return true;
    }
    if (result.kind === "saved") {
      setMessage({
        tone: "success",
        text: t(kind === "close" ? "inventory.closed" : "inventory.reopened", {
          name: runName(run),
        }),
      });
    } else if (result.kind === "refused") {
      setMessage({ tone: "error", text: refusalText(result.error) });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("inventory.conflict") });
    } else {
      setMessage({ tone: "error", text: t("inventory.gone") });
    }
    setPending(null);
    return false;
  };

  /** Creates the run and opens its capture page; refusals stay in the dialog. */
  const submitRun = async (input: RunInput): Promise<RunWriteResult> => {
    const result = await create(input);
    if (result.kind === "saved") {
      if (result.run) {
        navigate(`/inventur/${encodeURIComponent(result.run.id)}`);
      } else {
        void reload();
      }
    }
    return result;
  };

  const pendingName = pending ? runName(pending.run) : "";
  const confirm = pending
    ? pending.kind === "close"
      ? {
          title: t("inventory.close.title", { name: pendingName }),
          body: t("inventory.close.body"),
          confirmLabel: t("inventory.close.confirm"),
          tone: "accent" as ConfirmTone,
        }
      : {
          title: t("inventory.reopen.title", { name: pendingName }),
          body: t("inventory.reopen.body"),
          confirmLabel: t("inventory.reopen.confirm"),
          tone: "success" as ConfirmTone,
        }
    : null;

  return (
    <section className={listStyles.page} aria-labelledby={headingId}>
      <h1 id={headingId}>{t("inventory.list.title")}</h1>
      {canManage && (
        <div className={styles.toolbar}>
          <button
            type="button"
            tabIndex={0}
            className={toolbarStyles.addButton}
            aria-label={t("inventory.list.add")}
            title={t("inventory.list.add")}
            onClick={() => setAdding(true)}
          >
            <PlusIcon />
            <span className={toolbarStyles.addLabel}>{t("inventory.list.add")}</span>
          </button>
        </div>
      )}
      {state.status === "loading" && <ViewState kind="loading" />}
      {state.status === "error" && (
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={() => void reload()}
        />
      )}
      {state.status === "ready" &&
        (state.runs.length === 0 ? (
          <ViewState
            kind="empty"
            icon={SlidersIcon}
            text={canManage ? t("inventory.list.empty") : t("inventory.list.emptyUser")}
          />
        ) : (
          <table className={tableStyles.table}>
            <caption className={tableStyles.visuallyHidden}>{t("inventory.list.title")}</caption>
            <thead>
              <tr>
                <th scope="col">{t("inventory.column.date")}</th>
                <th scope="col">{t("inventory.column.location")}</th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("inventory.column.articles")}
                </th>
                <th scope="col" className={tableStyles.numeric}>
                  {t("inventory.column.value")}
                </th>
                <th scope="col">{t("inventory.column.status")}</th>
                <th scope="col" className={tableStyles.actionsHeader}>
                  {t("common.column.actions")}
                </th>
              </tr>
            </thead>
            <tbody>
              {state.runs.map((run) => {
                const name = runName(run);
                const open = run.status === "open";
                const href = open
                  ? `/inventur/${encodeURIComponent(run.id)}`
                  : `/inventur/${encodeURIComponent(run.id)}/auswertung`;
                const actionLabel = open
                  ? t("inventory.action.open", { name })
                  : t("inventory.action.view", { name });
                // The server's first closable day decides; without it the run is not closable from the browser.
                const closableDay = run.closableFrom;
                const closable = closableDay !== undefined && isClosableToday(closableDay);
                return (
                  <tr key={run.id}>
                    <th scope="row" className={tableStyles.name}>
                      <span className={tableStyles.nameText}>
                        {formatCalendarDate(run.inventoryDate)}
                      </span>
                    </th>
                    <td data-label={t("inventory.column.location")}>{run.location.name}</td>
                    <td className={tableStyles.numeric} data-label={t("inventory.column.articles")}>
                      {run.articleCount.toLocaleString("de-DE")}
                    </td>
                    <td className={tableStyles.numeric} data-label={t("inventory.column.value")}>
                      {formatEuro(run.inventoryValue)}
                    </td>
                    <td data-label={t("inventory.column.status")}>{statusLabel(run.status)}</td>
                    <td className={tableStyles.actions}>
                      <Link
                        to={href}
                        className={rowStyles.button}
                        data-tone={open ? "info" : "neutral"}
                        aria-label={actionLabel}
                        title={actionLabel}
                      >
                        {open ? <PencilIcon /> : <EyeIcon />}
                      </Link>
                      {canManage && run.status === "open" && (
                        <RowActionButton
                          tone="accent"
                          icon={<PauseCircleIcon />}
                          label={t("inventory.action.close", { name })}
                          disabled={!closable}
                          disabledReason={
                            closable || closableDay === undefined
                              ? undefined
                              : t("inventory.refusal.tooEarly", {
                                  date: formatCalendarDate(closableDay),
                                })
                          }
                          onClick={() => setPending({ kind: "close", run })}
                        />
                      )}
                      {canManage && run.status === "closed" && (
                        <RowActionButton
                          tone="success"
                          icon={<RotateCcwIcon />}
                          label={t("inventory.action.reopen", { name })}
                          onClick={() => setPending({ kind: "reopen", run })}
                        />
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        ))}
      <ConfirmDialog
        open={pending !== null}
        title={confirm?.title ?? ""}
        body={confirm?.body ?? ""}
        confirmLabel={confirm?.confirmLabel ?? ""}
        tone={confirm?.tone ?? "neutral"}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      {canManage && (
        <InventoryRunDialog
          open={adding}
          mode="add"
          locations={locations}
          unbookedRuns={
            state.status === "ready"
              ? state.runs
                  .filter((run) => run.status !== "booked")
                  .map((run) => ({
                    locationId: run.location.id,
                    locationName: run.location.name,
                    inventoryDate: run.inventoryDate,
                  }))
              : []
          }
          onClose={() => setAdding(false)}
          onSubmit={submitRun}
        />
      )}
      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
