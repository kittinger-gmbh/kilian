import { useEffect, useId, useRef, useState } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router";
import { BackLink } from "../../../components/BackLink";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { DetailsPlaceholder, Fields } from "../../../components/DetailsParts";
import { HistorySection } from "../../../components/HistoryList";
import { AlertTriangleIcon } from "../../../components/Icons";
import { StatusBar, type StatusMessage } from "../../../components/StatusBar";
import { formatDate, formatTime } from "../../../components/formatStamp";
import { useDetails } from "../../../components/useDetails";
import { t, type MessageKey } from "../../../i18n/de";
import { useSession } from "../../../session/sessionContext";
import { cardTerminalHistoryFormat } from "./cardTerminalHistory";
import { CardTerminalStatusBadge } from "./cardTerminalStatus";
import { PinReveal } from "./PinReveal";
import { RenameCardTerminalDialog } from "./RenameCardTerminalDialog";
import { useCardTerminalsAdmin, type CardTerminalWithEtag } from "./useCardTerminals";
import styles from "./CardTerminalDetailsPage.module.css";

/** Reads every 5 s while the tab is visible (ui-routes.md "Admin: terminal details"). */
const POLL_MS = 5000;
const LIST = "/admin/kartenterminals";

/** The reason texts of a menu lock that is not active (ui-routes.md "Menüsperre"). */
const LOCK_REASON_KEYS: Record<string, MessageKey> = {
  readerOffline: "cardTerminals.lock.reason.readerOffline",
  unsupportedFirmware: "cardTerminals.lock.reason.unsupportedFirmware",
  unsupportedModel: "cardTerminals.lock.reason.unsupportedModel",
  actionFailed: "cardTerminals.lock.reason.actionFailed",
  timeout: "cardTerminals.lock.reason.actionFailed",
  serviceUnavailable: "cardTerminals.lock.reason.serviceUnavailable",
};

/** Details of one card terminal (`/admin/kartenterminals/:id`): device, menu lock, registers and history. */
export default function CardTerminalDetailsPage() {
  const { id = "" } = useParams();
  const { get, rename, setActive, retryMenuLock, remove, history } = useCardTerminalsAdmin();
  const { state, version, refresh, retry } = useDetails<CardTerminalWithEtag>(get, id);
  const { hasPermission } = useSession();
  const canViewPin = hasPermission("cardTerminals.pin.view");
  const navigate = useNavigate();
  const location = useLocation();
  // A message handed over by the list (after pairing) is shown once.
  const [message, setMessage] = useState<StatusMessage | null>(
    () => (location.state as { statusMessage?: StatusMessage } | null)?.statusMessage ?? null,
  );
  const [renaming, setRenaming] = useState(false);
  const [toggling, setToggling] = useState(false);
  const [removing, setRemoving] = useState(false);
  const headingId = useId();
  const deviceId = useId();
  const lockId = useId();
  const registersId = useId();

  useEffect(() => {
    if ((location.state as { statusMessage?: StatusMessage } | null)?.statusMessage) {
      navigate(location.pathname, { replace: true, state: null });
    }
  }, [location, navigate]);

  // Polls silently; the reference is kept so the interval starts once per page.
  const refreshRef = useRef(refresh);
  useEffect(() => {
    refreshRef.current = refresh;
  });
  useEffect(() => {
    const timer = setInterval(() => {
      if (document.visibilityState !== "hidden") refreshRef.current();
    }, POLL_MS);
    return () => clearInterval(timer);
  }, []);

  const name = state.status === "ready" ? state.details.details.name : null;
  useEffect(() => {
    if (name !== null) document.title = `${name} – KILIAN`;
  }, [name]);

  if (state.status !== "ready") {
    return (
      <DetailsPlaceholder
        state={state}
        fallback={LIST}
        title={t("cardTerminals.details.title")}
        goneText={t("cardTerminals.details.gone")}
        onRetry={retry}
      />
    );
  }

  const { details, etag } = state.details;
  const { menuLock } = details;

  /** A write answered `gone`: leave for the list with the message. */
  const leaveForList = (text: string) =>
    navigate(LIST, { state: { statusMessage: { tone: "error", text } } });

  const activate = async () => {
    const result = await retryMenuLock(id, etag);
    if (result.kind === "saved") {
      setMessage(
        result.details.menuLock.active
          ? { tone: "success", text: t("cardTerminals.lock.activated", { name: details.name }) }
          : { tone: "error", text: t("cardTerminals.lock.failed") },
      );
      refresh();
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("cardTerminals.conflict") });
      refresh();
    } else if (result.kind === "gone") {
      leaveForList(t("cardTerminals.gone"));
    } else {
      setMessage({ tone: "error", text: t("cardTerminals.saveFailed") });
    }
  };

  const battery =
    details.batteryLevel !== null && details.batteryLevel !== undefined
      ? t("cardTerminals.device.batteryValue", { level: String(details.batteryLevel) })
      : "–";
  const lockReason = menuLock.error ? LOCK_REASON_KEYS[menuLock.error] : undefined;

  return (
    <section className={styles.page} aria-labelledby={headingId}>
      <BackLink fallback={LIST} />
      <div className={styles.titleRow}>
        <h1 id={headingId} className={styles.title}>
          <span>{details.name}</span> <CardTerminalStatusBadge status={details.status} />
        </h1>
        <div className={styles.actions}>
          <button
            type="button"
            tabIndex={0}
            className={styles.secondary}
            onClick={() => setRenaming(true)}
          >
            {t("cardTerminals.action.rename")}
          </button>
          <button
            type="button"
            tabIndex={0}
            className={styles.secondary}
            onClick={() => setToggling(true)}
          >
            {t(
              details.isActive
                ? "cardTerminals.action.deactivate"
                : "cardTerminals.action.activate",
            )}
          </button>
          <button
            type="button"
            tabIndex={0}
            className={styles.danger}
            onClick={() => setRemoving(true)}
          >
            {t("cardTerminals.action.remove")}
          </button>
        </div>
      </div>

      <section className={styles.group} role="group" aria-labelledby={deviceId}>
        <h2 id={deviceId}>{t("cardTerminals.group.device")}</h2>
        <Fields
          items={[
            [t("cardTerminals.device.model"), details.deviceModel],
            [t("cardTerminals.device.serial"), details.deviceIdentifier ?? "–"],
            [t("cardTerminals.device.software"), details.firmwareVersion ?? "–"],
            [t("cardTerminals.device.battery"), battery],
            [t("cardTerminals.device.connection"), details.connectionType ?? "–"],
          ]}
        />
        {details.lastActivity && (
          <p>
            {t("cardTerminals.device.lastActivity", {
              dateTime: `${formatDate(details.lastActivity)} ${formatTime(details.lastActivity)}`,
            })}
          </p>
        )}
        {details.unpairedAtSumUp && (
          <p className={styles.warning}>
            <AlertTriangleIcon size={16} /> {t("cardTerminals.device.unpaired")}
          </p>
        )}
      </section>

      <section className={styles.group} role="group" aria-labelledby={lockId}>
        <h2 id={lockId}>{t("cardTerminals.group.lock")}</h2>
        {!menuLock.active && menuLock.error === "unsupportedModel" ? (
          // The device cannot have a menu lock (SumUp: unsupported model, e.g. Virtual Solo): payments are allowed anyway
          // (maintainer decision 2026-11-29), so this is information, not a warning, and there is nothing to activate.
          <>
            <p>{t("cardTerminals.lock.unsupported")}</p>
            <p>{t("cardTerminals.lock.reason.unsupportedModel")}</p>
            <p>{t("cardTerminals.lock.unsupported.hint")}</p>
          </>
        ) : menuLock.active ? (
          <>
            <p>{t("cardTerminals.lock.active")}</p>
            {canViewPin && (
              <PinReveal
                terminalId={id}
                etag={etag}
                onMessage={setMessage}
                onChanged={() => refresh()}
              />
            )}
          </>
        ) : (
          <>
            <p className={styles.warning}>
              <AlertTriangleIcon size={16} /> {t("cardTerminals.lock.notActive")}
            </p>
            {lockReason && <p>{t(lockReason)}</p>}
            <p>{t("cardTerminals.lock.hint")}</p>
            <div className={styles.actions}>
              <button
                type="button"
                tabIndex={0}
                className={styles.primary}
                onClick={() => void activate()}
              >
                {t("cardTerminals.lock.activate")}
              </button>
            </div>
          </>
        )}
      </section>

      <section className={styles.group} role="group" aria-labelledby={registersId}>
        <h2 id={registersId}>{t("cardTerminals.group.registers")}</h2>
        {details.registers.length === 0 ? (
          <p>{t("cardTerminals.registers.none")}</p>
        ) : (
          <ul>
            {details.registers.map((register) => (
              <li key={register.id}>
                <Link to={`/admin/kassen/${register.id}`}>{register.name}</Link>
              </li>
            ))}
          </ul>
        )}
      </section>

      <HistorySection
        loadHistory={() => history(id)}
        refreshKey={`${id}:${version}`}
        {...cardTerminalHistoryFormat}
      />

      <RenameCardTerminalDialog
        open={renaming}
        name={details.name}
        onCancel={() => setRenaming(false)}
        onSubmit={(newName) => rename(id, newName, etag)}
        onDone={(result) => {
          setRenaming(false);
          if (result.kind === "saved") {
            setMessage({
              tone: "success",
              text: t("cardTerminals.renamed", { name: result.details.name }),
            });
            refresh();
          } else if (result.kind === "gone") {
            leaveForList(t("cardTerminals.gone"));
          } else {
            setMessage({ tone: "warning", text: t("cardTerminals.conflict") });
            refresh();
          }
        }}
      />

      <ConfirmDialog
        open={toggling}
        title={t(
          details.isActive ? "cardTerminals.deactivate.title" : "cardTerminals.activate.title",
          {
            name: details.name,
          },
        )}
        body={t(details.isActive ? "cardTerminals.deactivate.body" : "cardTerminals.activate.body")}
        confirmLabel={t(
          details.isActive ? "cardTerminals.deactivate.confirm" : "cardTerminals.activate.confirm",
        )}
        tone={details.isActive ? "accent" : "success"}
        onCancel={() => setToggling(false)}
        onConfirm={async () => {
          const result = await setActive(id, !details.isActive, etag);
          if (result.kind === "saved") {
            setToggling(false);
            setMessage({
              tone: "success",
              text: t(
                result.details.isActive ? "cardTerminals.activated" : "cardTerminals.deactivated",
                { name: details.name },
              ),
            });
            refresh();
            return false;
          }
          if (result.kind === "refused") {
            setToggling(false);
            setMessage({ tone: "error", text: t("cardTerminals.refusal.cardPaymentRunning") });
            refresh();
            return false;
          }
          if (result.kind === "conflict") {
            setToggling(false);
            setMessage({ tone: "warning", text: t("cardTerminals.conflict") });
            refresh();
            return false;
          }
          if (result.kind === "gone") {
            setToggling(false);
            leaveForList(t("cardTerminals.gone"));
            return false;
          }
          // Any other failure keeps the dialog open for a retry.
          setMessage({ tone: "error", text: t("cardTerminals.saveFailed") });
          return true;
        }}
      />

      <ConfirmDialog
        open={removing}
        title={t("cardTerminals.remove.title", { name: details.name })}
        body={t("cardTerminals.remove.body")}
        confirmLabel={t("cardTerminals.remove.confirm")}
        tone="danger"
        onCancel={() => setRemoving(false)}
        onConfirm={async () => {
          const result = await remove(id, etag);
          if (result.kind === "deleted") {
            navigate(LIST, {
              state: {
                statusMessage: {
                  tone: "success",
                  text: t("cardTerminals.removed", { name: details.name }),
                },
              },
            });
            return false;
          }
          if (result.kind === "refused" && result.code === "terminalAssigned") {
            setRemoving(false);
            setMessage({
              tone: "error",
              text: t("cardTerminals.remove.assigned", {
                registers: details.registers.map((register) => register.name).join(", "),
              }),
            });
            refresh();
            return false;
          }
          if (result.kind === "refused" && result.code === "cardPaymentRunning") {
            setRemoving(false);
            setMessage({ tone: "error", text: t("cardTerminals.remove.running") });
            refresh();
            return false;
          }
          if (result.kind === "conflict") {
            setRemoving(false);
            setMessage({ tone: "warning", text: t("cardTerminals.conflict") });
            refresh();
            return false;
          }
          if (result.kind === "gone") {
            setRemoving(false);
            leaveForList(t("cardTerminals.gone"));
            return false;
          }
          // Refused by the identity provider or any other failure: nothing was removed, the dialog stays open.
          setMessage({ tone: "error", text: t("cardTerminals.saveFailed") });
          return true;
        }}
      />

      <StatusBar message={message} onDismiss={() => setMessage(null)} />
    </section>
  );
}
