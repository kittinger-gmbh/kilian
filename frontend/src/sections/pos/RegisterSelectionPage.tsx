import { useCallback, useEffect, useId, useRef, useState } from "react";
import { Link, useLocation, useNavigate } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { AlertTriangleIcon, CashRegisterIcon, CheckCircleIcon } from "../../components/Icons";
import { formatTime } from "../../components/formatStamp";
import { StatusBar, type StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import { useSession } from "../../session/useSession";
import { handedOver } from "../articles/handedOver";
import { cardTerminalStatusText } from "../admin/cardTerminals/cardTerminalStatus";
import { formatEuro } from "../../lib/formatEuro";
import { wantsRegisterSelection } from "./chooseRegister";
import { readLastRegister, writeLastRegister } from "./lastRegister";
import { usePosApi } from "./usePosApi";
import type { Register } from "./types";
import styles from "./RegisterSelectionPage.module.css";
import receiptStyles from "./ReceiptOutcome.module.css";
import { ViewState } from "../../components/ViewState";

/** `yyyy-MM-dd` as `dd.MM.yyyy`, read from the string so no time zone shifts the day. */
function germanDay(isoDay: string): string {
  const [year, month, day] = isoDay.split("-");
  return `${day}.${month}.${year}`;
}

/**
 * The register a tap preselects (research R10): the one remembered on this browser when it is still active, else the
 * only active register. A deactivated register is never preselected.
 */
function preselected(registers: readonly Register[]): string | null {
  const active = registers.filter((register) => register.isActive);
  const remembered = readLastRegister();
  if (remembered && active.some((register) => register.id === remembered)) {
    return remembered;
  }
  return active.length === 1 ? (active[0]?.id ?? null) : null;
}

/** The address that opens a register: its closing screen while an earlier day is still open, else the sale screen. */
function registerPath(register: Register): string {
  return register.dayStatus === "closingMissing"
    ? `/kassa/${encodeURIComponent(register.id)}/tagesabschluss`
    : `/kassa/${encodeURIComponent(register.id)}`;
}

/** The status line of a tile: text per day state, with an icon; a missing closing is a warning. */
function StatusLine({ register }: { register: Register }) {
  switch (register.dayStatus) {
    case "open":
      return (
        <span className={styles.status}>
          <CashRegisterIcon size={20} />
          {t("pos.status.open", {
            time: register.openedAt ? formatTime(register.openedAt) : "",
          })}
        </span>
      );
    case "closed":
      return (
        <span className={styles.status}>
          <CheckCircleIcon size={20} />
          {t("pos.status.closed")}
        </span>
      );
    case "closingMissing":
      return (
        <span className={`${styles.status} ${styles.warning}`}>
          <AlertTriangleIcon size={20} />
          {t("pos.status.closingMissing", {
            date: register.openDayDate ? germanDay(register.openDayDate) : "",
          })}
        </span>
      );
    default:
      return (
        <span className={styles.status}>
          <CashRegisterIcon size={20} />
          {t("pos.status.none")}
        </span>
      );
  }
}

/** The fiscal status lines of a tile (feature 012), the most important first: text with a warning icon, never colour alone. */
function FiscalLines({ register }: { register: Register }) {
  const { fiscal } = register;
  const lines: string[] = [];
  if (fiscal.status === "notFiscalized" || fiscal.status === "connected") {
    lines.push(t("pos.select.status.notFiscalized"));
  }
  if (fiscal.outageSince) {
    lines.push(t("pos.select.status.outage", { time: formatTime(fiscal.outageSince) }));
  }
  if (fiscal.status === "inOperation" && !fiscal.printerReady) {
    lines.push(t("pos.select.status.printerNotReady"));
  }
  return lines.map((line) => (
    <span key={line} className={`${styles.status} ${styles.warning}`}>
      <AlertTriangleIcon size={20} />
      {line}
    </span>
  ));
}

/** The answer of one load attempt; the attempt number tells whether it answers the current request. */
type Answer =
  | { attempt: number; status: "error"; network: boolean; traceId?: string }
  | { attempt: number; status: "ready"; registers: Register[] };

/**
 * The register selection (`/kassa`, feature 010): one tile per active register with its cash state and day status. The
 * tile of the last register used here (or the only active one) is preselected and focused; "Kassa öffnen" opens it.
 */
export function RegisterSelectionPage() {
  const api = usePosApi();
  const navigate = useNavigate();
  const { hasPermission } = useSession();
  const location = useLocation();
  const headingId = useId();
  // A message handed over by another page (after a day closing) is shown once: the address is replaced without it.
  const [message, setMessage] = useState<StatusMessage | null>(() => handedOver(location.state));
  // "Kasse wechseln" (router state) and a handed-over message show the selection instead of reopening the last register.
  // Decided once on arrival: the replacement that drops the message from the state must not start the auto-open.
  const [suppressAutoOpen] = useState(
    () => wantsRegisterSelection(location.state) || handedOver(location.state) !== null,
  );
  const dismissMessage = useCallback(() => setMessage(null), []);
  useEffect(() => {
    if (handedOver(location.state)) {
      void navigate(`${location.pathname}${location.search}`, { replace: true, state: null });
    }
  }, [location, navigate]);
  const [attempt, setAttempt] = useState(0);
  const [answer, setAnswer] = useState<Answer | null>(null);
  // The tile the person tapped; until then the preselection applies.
  const [chosen, setChosen] = useState<string | null>(null);
  const tiles = useRef(new Map<string, HTMLButtonElement>());
  const focused = useRef(false);

  useEffect(() => {
    let current = true;
    api.listRegisters().then(
      (registers) => {
        if (current) setAnswer({ attempt, status: "ready", registers });
      },
      (error: unknown) => {
        if (current && !(error instanceof SessionExpiredError)) {
          setAnswer({
            attempt,
            status: "error",
            network: error instanceof NetworkError,
            traceId: error instanceof ApiError ? (error.traceId ?? undefined) : undefined,
          });
        }
      },
    );
    return () => {
      current = false;
    };
  }, [api, attempt]);

  // Until the answer of the current attempt is in, the page is loading.
  const load = answer?.attempt === attempt ? answer : null;
  const registers = load?.status === "ready" ? load.registers : [];
  const active = registers.filter((register) => register.isActive);
  const selectedId = chosen ?? preselected(registers);
  const selected = active.find((register) => register.id === selectedId) ?? null;

  // The preselected tile takes the focus once it is shown; later taps move the selection only.
  useEffect(() => {
    if (!focused.current && selectedId) {
      focused.current = true;
      tiles.current.get(selectedId)?.focus();
    }
  }, [selectedId]);

  // The register of the last visit opens by itself while it is still active; the history entry is replaced, so Back
  // does not return to a selection that would open it again.
  const remembered = suppressAutoOpen || load?.status !== "ready" ? null : readLastRegister();
  const autoOpen = active.find((register) => register.id === remembered) ?? null;
  const autoOpenPath = autoOpen ? registerPath(autoOpen) : null;
  useEffect(() => {
    if (autoOpenPath !== null) void navigate(autoOpenPath, { replace: true });
  }, [autoOpenPath, navigate]);

  const open = (register: Register) => {
    writeLastRegister(register.id);
    void navigate(registerPath(register));
  };

  let body;
  if (load === null || autoOpen !== null) {
    body = <ViewState kind="loading" />;
  } else if (load.status === "error") {
    body = (
      <ViewState
        kind="error"
        text={
          load.network
            ? t("error.network.body")
            : t("error.unexpected.body", { traceId: load.traceId ?? "-" })
        }
        onRetry={() => setAttempt((current) => current + 1)}
      />
    );
  } else if (active.length === 0) {
    body = (
      <ViewState
        kind="empty"
        icon={CashRegisterIcon}
        text={t("pos.select.none")}
        action={
          hasPermission("registers.manage") ? (
            <Link to="/admin/kassen" className={styles.link}>
              {t("pos.select.manage")}
            </Link>
          ) : undefined
        }
      />
    );
  } else {
    body = (
      <>
        <div role="group" aria-labelledby={headingId} className={styles.grid}>
          {active.map((register) => {
            const isSelected = register.id === selectedId;
            const notPrinted = Number(register.fiscal.receiptsNotPrinted);
            return (
              <div key={register.id} className={styles.cell}>
                <button
                  type="button"
                  tabIndex={0}
                  ref={(element) => {
                    if (element) tiles.current.set(register.id, element);
                    else tiles.current.delete(register.id);
                  }}
                  aria-pressed={isSelected}
                  className={isSelected ? `${styles.tile} ${styles.selected}` : styles.tile}
                  onClick={() => setChosen(register.id)}
                  onDoubleClick={() => open(register)}
                >
                  <span className={styles.name}>{register.name}</span>
                  <span className={styles.location}>{register.location.name}</span>
                  <span className={styles.balance}>
                    {t("pos.select.balance", { amount: formatEuro(register.balance) })}
                  </span>
                  {register.cardTerminal && (
                    <span className={styles.card}>
                      {register.cardTerminal.status === "offline" && (
                        <AlertTriangleIcon size={20} />
                      )}
                      {t("pos.card.tile", {
                        name: register.cardTerminal.name,
                        status: cardTerminalStatusText(register.cardTerminal.status),
                      })}
                    </span>
                  )}
                  <StatusLine register={register} />
                  <FiscalLines register={register} />
                </button>
                {notPrinted > 0 && (
                  <p className={receiptStyles.notPrinted}>
                    <AlertTriangleIcon size={20} />
                    <Link to={`/kassa/${encodeURIComponent(register.id)}/tagesabschluss#belege`}>
                      {t("pos.receipts.notPrinted", { count: notPrinted })}
                    </Link>
                  </p>
                )}
              </div>
            );
          })}
        </div>
        <div className={styles.actions}>
          <button
            type="button"
            tabIndex={0}
            className={styles.primary}
            data-touch="primary"
            disabled={selected === null}
            onClick={() => selected && open(selected)}
          >
            {t("pos.select.open")}
          </button>
        </div>
      </>
    );
  }

  return (
    <section className={styles.page} aria-labelledby={headingId} data-density="touch">
      <h1 id={headingId} className={styles.title}>
        {t("pos.select.title")}
      </h1>
      {body}
      <StatusBar message={message} onDismiss={dismissMessage} />
    </section>
  );
}
