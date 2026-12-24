import { useCallback, useEffect, useState } from "react";
import { t, type MessageKey } from "../../../../i18n/de";
import { formatDate, formatTime } from "../../../../components/formatStamp";
import { AlertCircleIcon, AlertTriangleIcon, CheckCircleIcon } from "../../../../components/Icons";
import { useFiscalConnection, type FiscalConnection } from "./useFiscalConnection";
import styles from "./FiscalConnectionStatus.module.css";

type Tone = "ready" | "warning" | "error" | "neutral";

/** The text, its optional hint and the tone of a status (ui-routes.md "Admin: fiskaltrust-Verbindung"). */
function connectionText(connection: FiscalConnection): {
  text: string;
  hint: string | null;
  tone: Tone;
} {
  const when = connection.lastEchoAt
    ? `${formatDate(connection.lastEchoAt)} ${formatTime(connection.lastEchoAt)}`
    : "–";
  const message = (key: MessageKey, tone: Tone, hint: MessageKey | null = null) => ({
    text: t(key, { time: when }),
    hint: hint ? t(hint) : null,
    tone,
  });
  switch (connection.status) {
    case "notConfigured":
      return message(
        "fiscal.connection.notConfigured",
        "warning",
        "fiscal.connection.notConfigured.hint",
      );
    case "unknown":
      return message("fiscal.connection.unknown", "neutral");
    case "connected":
      return message("fiscal.connection.connected", "ready");
    case "unreachable":
      return message("fiscal.connection.unreachable", "warning");
    case "credentialsRejected":
      return message("fiscal.connection.credentialsRejected", "error");
  }
}

/**
 * The read-only status "fiskaltrust-Verbindung" (FR-047, FR-048): text and icon, the time of the last echo and
 * "Erneut prüfen". It is checked when it is shown; it shows no value of the configuration (FR-049). Shown to Admins
 * with `fiscal.manage` only, in the "Fiskalisierung" tab and in the toolbar of the register list.
 */
export function FiscalConnectionStatus() {
  const { load } = useFiscalConnection();
  const [connection, setConnection] = useState<FiscalConnection | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let cancelled = false;
    load(true).then(
      (result) => {
        if (!cancelled) setConnection(result);
      },
      () => undefined,
    );
    return () => {
      cancelled = true;
    };
  }, [load]);

  const check = useCallback(() => {
    setBusy(true);
    load(true).then(
      (result) => {
        setConnection(result);
        setBusy(false);
      },
      () => setBusy(false),
    );
  }, [load]);

  if (connection === null) return null;

  const { text, hint, tone } = connectionText(connection);
  const Icon =
    tone === "ready" ? CheckCircleIcon : tone === "warning" ? AlertTriangleIcon : AlertCircleIcon;
  return (
    <div className={styles.box}>
      <div role="status" className={`${styles.status} ${styles[tone]}`}>
        <Icon size={18} />
        <span className={styles.text}>
          <span>{text}</span>
          {hint && <span className={styles.hint}>{hint}</span>}
        </span>
      </div>
      <button type="button" tabIndex={0} className={styles.button} disabled={busy} onClick={check}>
        {t("fiscal.connection.check")}
      </button>
    </div>
  );
}
