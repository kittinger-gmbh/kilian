import { useCallback, useEffect, useId, useRef, useState } from "react";
import { useNavigate, useParams } from "react-router";
import { NetworkError, NotFoundError, ApiError, SessionExpiredError } from "../../../api/client";
import { t } from "../../../i18n/de";
import { BackLink } from "../../../components/BackLink";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { HistorySection, type Stamp } from "../../../components/HistoryList";
import { PauseCircleIcon, PencilIcon, RotateCcwIcon, TrashIcon } from "../../../components/Icons";
import { RowActionButton } from "../../../components/RowActionButton";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { formatDate, formatTime } from "../../../components/formatStamp";
import { closedTexts, confirmTexts, type VendorConfirmKind } from "./confirmTexts";
import { VendorFormDialog, type VendorInput } from "./VendorFormDialog";
import { vendorHistoryFormat } from "./vendorHistory";
import { useVendorApi, type UpdateResult, type VendorDetails } from "./useVendors";
import { formatCalculationFactor } from "./calculationFactor";
import styles from "../../../components/DetailsPage.module.css";
import { ViewState } from "../../../components/ViewState";
import { Badge } from "../../../components/Badge";

type State =
  | { status: "loading" }
  | { status: "ready"; details: VendorDetails }
  | { status: "gone" }
  | { status: "error"; network: boolean; traceId?: string };

function stampText(stamp: Stamp): string {
  const params = { date: formatDate(stamp.at), time: formatTime(stamp.at) };
  return stamp.by
    ? t("vendors.details.stamp", { ...params, name: stamp.by })
    : t("common.history.entry.when", params);
}

/** Read-only details of one vendor (`/admin/lieferanten/:id`) with the full history below. */
export default function VendorDetailsPage() {
  const { id = "" } = useParams();
  const { get, update, setActive, remove, getHistory } = useVendorApi();
  const navigate = useNavigate();
  const [state, setState] = useState<State>({ status: "loading" });
  // Bumped after a save: details and history are read again.
  const [version, setVersion] = useState(0);
  const [attempt, setAttempt] = useState(0);
  const [editing, setEditing] = useState(false);
  const [pending, setPending] = useState<VendorConfirmKind | null>(null);
  const [message, setMessage] = useState<StatusMessage | null>(null);
  const dismissMessage = useCallback(() => setMessage(null), []);
  const headingId = useId();
  const loadedFor = useRef<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    // A new vendor (or a retry) starts from the loading state; a refresh after a save keeps the page.
    if (loadedFor.current !== id) {
      setState({ status: "loading" });
    }
    get(id).then(
      (details) => {
        if (cancelled) return;
        loadedFor.current = id;
        setState({ status: "ready", details });
      },
      (error: unknown) => {
        if (cancelled || error instanceof SessionExpiredError) return;
        loadedFor.current = null;
        setState(
          error instanceof NotFoundError
            ? { status: "gone" }
            : {
                status: "error",
                network: error instanceof NetworkError,
                traceId: error instanceof ApiError ? error.traceId : undefined,
              },
        );
      },
    );
    return () => {
      cancelled = true;
    };
  }, [get, id, version, attempt]);

  const name = state.status === "ready" ? state.details.vendor.name : null;
  useEffect(() => {
    if (name === null) return;
    document.title = `${name} – KILIAN`;
  }, [name]);

  const submit = async (input: VendorInput, etag?: string): Promise<UpdateResult> => {
    const result = await update(id, input, etag ?? "");
    if (result.kind === "saved") {
      setMessage({ tone: "success", text: t("vendors.saved", { name: input.name.trim() }) });
      setVersion((v) => v + 1);
    }
    return result;
  };

  /** Back to the list; the message is shown there once (see VendorsPage). */
  const leave = (message: StatusMessage) =>
    navigate("/admin/lieferanten", { state: { statusMessage: message } });

  /** Runs after the user confirmed; resolves `true` when the dialog must stay open (network failure). */
  const confirmPending = async (): Promise<boolean> => {
    if (state.status !== "ready" || pending === null) return false;
    const { vendor, etag } = state.details;
    const result =
      pending === "delete"
        ? await remove(id, etag)
        : await setActive(id, pending === "reactivate", etag);
    if (result.kind === "failed") return true;
    const kind = pending;
    setPending(null);
    if (result.kind === "hasArticles") {
      setMessage({
        tone: "error",
        text: t("vendors.hasArticles", { name: vendor.name, count: result.count }),
      });
    } else if (result.kind === "hasStockMovements") {
      setMessage({
        tone: "error",
        text: t("vendors.hasStockMovements", { name: vendor.name, count: result.count }),
      });
    } else if (result.kind === "gone") {
      leave({ tone: "error", text: t("vendors.gone") });
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("vendors.conflict") });
      setVersion((v) => v + 1);
    } else if (kind === "delete") {
      leave({ tone: "success", text: t("vendors.deleted", { name: vendor.name }) });
    } else {
      const key = kind === "reactivate" ? "vendors.reactivated" : "vendors.deactivated";
      setMessage({ tone: "success", text: t(key, { name: vendor.name }) });
      setVersion((v) => v + 1);
    }
    return false;
  };

  const back = <BackLink fallback="/admin/lieferanten" />;

  if (state.status === "loading") {
    return (
      <section className={styles.page}>
        {back}
        <h1>{t("vendors.details.title")}</h1>
        <ViewState kind="loading" />
      </section>
    );
  }

  if (state.status === "gone") {
    return (
      <section className={styles.page}>
        {back}
        <h1>{t("vendors.details.title")}</h1>
        <ViewState kind="error" alert text={t("vendors.details.gone")} />
      </section>
    );
  }

  if (state.status === "error") {
    return (
      <section className={styles.page}>
        {back}
        <h1>{t("vendors.details.title")}</h1>
        <ViewState
          kind="error"
          text={
            state.network
              ? t("error.network.body")
              : t("error.unexpected.body", { traceId: state.traceId ?? "-" })
          }
          onRetry={() => setAttempt((n) => n + 1)}
        />
      </section>
    );
  }

  const { vendor, created, lastChanged } = state.details;
  return (
    <section className={styles.page} aria-labelledby={headingId}>
      {back}
      <div className={styles.titleRow}>
        <h1 id={headingId} className={styles.title}>
          <span>{vendor.name}</span>{" "}
          {!vendor.isActive && <Badge>{t("vendors.status.inactive")}</Badge>}
        </h1>
        <div className={styles.actions}>
          <RowActionButton
            tone="info"
            icon={<PencilIcon />}
            label={t("vendors.action.edit.label", { name: vendor.name })}
            onClick={() => setEditing(true)}
          />
          {vendor.isActive ? (
            <RowActionButton
              tone="accent"
              icon={<PauseCircleIcon />}
              label={t("vendors.action.deactivate.label", { name: vendor.name })}
              onClick={() => setPending("deactivate")}
            />
          ) : (
            <RowActionButton
              tone="success"
              icon={<RotateCcwIcon />}
              label={t("vendors.action.reactivate.label", { name: vendor.name })}
              onClick={() => setPending("reactivate")}
            />
          )}
          <RowActionButton
            tone="danger"
            icon={<TrashIcon />}
            label={t("vendors.action.delete.label", { name: vendor.name })}
            onClick={() => setPending("delete")}
          />
        </div>
      </div>
      <dl className={styles.details}>
        <div>
          <dt>{t("vendors.column.factor")}</dt>
          <dd className={styles.number}>{formatCalculationFactor(vendor.calculationFactor)}</dd>
        </div>
        <div>
          <dt>{t("vendors.column.activeArticles")}</dt>
          <dd className={styles.number}>{vendor.activeArticleCount.toLocaleString("de-DE")}</dd>
        </div>
        <div>
          <dt>{t("vendors.details.status")}</dt>
          <dd>{t(vendor.isActive ? "vendors.status.active" : "vendors.status.inactive")}</dd>
        </div>
      </dl>
      <div className={styles.stamps} role="group" aria-label={t("vendors.details.stamps")}>
        <dl className={styles.details}>
          <div>
            <dt>{t("vendors.details.created")}</dt>
            <dd>{stampText(created)}</dd>
          </div>
          <div>
            <dt>{t("vendors.details.lastChanged")}</dt>
            <dd>{stampText(lastChanged)}</dd>
          </div>
        </dl>
      </div>
      <HistorySection
        loadHistory={() => getHistory(id)}
        refreshKey={`${id}:${version}`}
        {...vendorHistoryFormat}
      />
      <ConfirmDialog
        open={pending !== null}
        {...(pending ? confirmTexts(pending, vendor.name) : closedTexts)}
        onCancel={() => setPending(null)}
        onConfirm={confirmPending}
      />
      <VendorFormDialog
        open={editing}
        mode="edit"
        vendorId={id}
        onClose={() => setEditing(false)}
        onSubmit={submit}
        loadVendor={get}
        onGone={() => leave({ tone: "error", text: t("vendors.gone") })}
      />
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
