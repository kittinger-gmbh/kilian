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

/** The reason texts of a lock request that proved nothing (ui-routes.md "Menüsperre"); `timeout` reads like `actionFailed`. */
const LOCK_REASON_KEYS: Record<string, MessageKey> = {
  readerOffline: "cardTerminals.lock.reason.readerOffline",
  actionFailed: "cardTerminals.lock.reason.actionFailed",
  timeout: "cardTerminals.lock.reason.actionFailed",
  serviceUnavailable: "cardTerminals.lock.reason.serviceUnavailable",
  configuration: "cardTerminals.lock.reason.configuration",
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
  const [locking, setLocking] = useState(false);
  const lockCard = useRef<HTMLElement>(null);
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

  /** "Menüsperre erneut versuchen" / "Menüsperre aktivieren"; focus returns to the card's first button afterwards. */
  const requestLock = async () => {
    setLocking(true);
    const result = await retryMenuLock(id, etag);
    setLocking(false);
    if (result.kind === "saved") {
      // The outcome is announced by the card's status region; only a lock that is now on gets a message.
      if (result.details.menuLock.state === "active") {
        setMessage({
          tone: "success",
          text: t("cardTerminals.lock.activated", { name: details.name }),
        });
      }
      refresh();
      // The card re-renders with the new state first, then the focus moves to its first button.
      setTimeout(() => lockCard.current?.querySelector("button")?.focus(), 0);
    } else if (result.kind === "conflict") {
      setMessage({ tone: "warning", text: t("cardTerminals.conflict") });
      refresh();
    } else if (result.kind === "gone") {
      leaveForList(t("cardTerminals.gone"));
    } else if (result.kind === "refused" && result.code === "menuLockUnavailable") {
      setMessage({ tone: "error", text: t("cardTerminals.lock.unavailable") });
      refresh();
    } else {
      setMessage({ tone: "error", text: t("cardTerminals.saveFailed") });
    }
  };

  const battery =
    details.batteryLevel !== null && details.batteryLevel !== undefined
      ? t("cardTerminals.device.batteryValue", { level: String(details.batteryLevel) })
      : "–";
  const lockReason = menuLock.error ? LOCK_REASON_KEYS[menuLock.error] : undefined;
  const lockButton = (label: MessageKey, primary: boolean) => (
    <div className={styles.actions}>
      <button
        type="button"
        tabIndex={0}
        className={primary ? styles.primary : styles.secondary}
        disabled={locking}
        onClick={() => void requestLock()}
      >
        {t(locking ? "cardTerminals.lock.retrying" : label)}
      </button>
    </div>
  );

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

      <section
        ref={lockCard}
        className={styles.group}
        role="group"
        aria-labelledby={lockId}
        data-lock-state={menuLock.state}
      >
        <h2 id={lockId}>{t("cardTerminals.group.lock")}</h2>
        {/* One status region per card: a changed state is announced once. */}
        <div role="status">
          {menuLock.state === "active" && <p>{t("cardTerminals.lock.title.active")}</p>}
          {menuLock.state === "unavailable" && (
            <>
              <p>{t("cardTerminals.lock.title.unavailable")}</p>
              <p>{t("cardTerminals.lock.text.unavailable")}</p>
            </>
          )}
          {menuLock.state === "unknown" && (
            <>
              <p>{t("cardTerminals.lock.title.unknown")}</p>
              <p>{t("cardTerminals.lock.text.unknown")}</p>
              {lockReason && <p>{t(lockReason)}</p>}
            </>
          )}
          {menuLock.state === "inactive" && (
            <>
              <p className={styles.warning}>
                <AlertTriangleIcon size={16} /> {t("cardTerminals.lock.title.inactive")}
              </p>
              {lockReason && <p>{t(lockReason)}</p>}
              <p>{t("cardTerminals.lock.hint")}</p>
            </>
          )}
        </div>
        {menuLock.state === "active" && canViewPin && (
          <PinReveal
            terminalId={id}
            etag={etag}
            onMessage={setMessage}
            onChanged={() => refresh()}
          />
        )}
        {(menuLock.state === "unavailable" || menuLock.state === "unknown") &&
          lockButton("cardTerminals.lock.retry", false)}
        {menuLock.state === "inactive" && lockButton("cardTerminals.lock.activate", true)}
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
