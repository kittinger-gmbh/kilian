import { useState } from "react";
import { ConfirmDialog } from "../../../components/ConfirmDialog";
import { t } from "../../../i18n/de";
import type { StatusMessage } from "../../../components/StatusBar";
import styles from "./CardTerminals.module.css";
import { useCardTerminalsAdmin } from "./useCardTerminals";

export interface PinRevealProps {
  terminalId: string;
  /** The ETag of the terminal as it was read (If-Match of "PIN neu erzeugen"). */
  etag: string;
  onMessage: (message: StatusMessage) => void;
  /** The terminal changed (a new PIN): the caller re-reads it. */
  onChanged: () => void;
}

/**
 * The menu PIN of an active terminal (ui-routes.md "Admin: terminal details", Menüsperre): "PIN anzeigen" fetches the
 * PIN on request only; while revealed it is in the DOM, hidden again on "PIN verbergen" and dropped on unmount. The
 * "PIN neu erzeugen" confirmation sets a new PIN at the terminal and shows it.
 */
export function PinReveal({ terminalId, etag, onMessage, onChanged }: PinRevealProps) {
  const { revealPin, renewPin } = useCardTerminalsAdmin();
  const [pin, setPin] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [renewing, setRenewing] = useState(false);

  const reveal = async () => {
    setBusy(true);
    const result = await revealPin(terminalId);
    setBusy(false);
    if (result.kind === "pin") {
      setPin(result.pin);
    } else {
      onMessage({
        tone: "error",
        text: t(
          result.kind === "refused" && result.code === "pinUnavailable"
            ? "cardTerminals.pin.unavailable"
            : "cardTerminals.pin.loadFailed",
        ),
      });
    }
  };

  /** Resolves `true` when the dialog must stay open (a failure that can be retried). */
  const renew = async (): Promise<boolean> => {
    const result = await renewPin(terminalId, etag);
    if (result.kind === "pin") {
      setPin(result.pin);
      setRenewing(false);
      onMessage({ tone: "success", text: t("cardTerminals.pin.renewed") });
      onChanged();
      return false;
    }
    setRenewing(false);
    if (result.kind === "refused" && result.code === "pinUnavailable") {
      onMessage({ tone: "error", text: t("cardTerminals.pin.unavailable") });
    } else if (result.kind === "refused" && result.code === "menuLockUnavailable") {
      onMessage({ tone: "error", text: t("cardTerminals.lock.unavailable") });
      onChanged();
    } else if (result.kind === "conflict" || result.kind === "gone") {
      onMessage({ tone: "warning", text: t("cardTerminals.conflict") });
      onChanged();
    } else {
      onMessage({ tone: "error", text: t("cardTerminals.saveFailed") });
    }
    return false;
  };

  const revealed = pin !== null;
  return (
    <div>
      <div className={styles.pinActions}>
        <button
          type="button"
          tabIndex={0}
          className={styles.pinButton}
          aria-pressed={revealed}
          disabled={busy}
          onClick={() => (revealed ? setPin(null) : void reveal())}
        >
          {t(revealed ? "cardTerminals.pin.hide" : "cardTerminals.pin.show")}
        </button>
        <button
          type="button"
          tabIndex={0}
          className={styles.pinButton}
          onClick={() => setRenewing(true)}
        >
          {t("cardTerminals.pin.renew")}
        </button>
      </div>
      <div aria-live="polite">{revealed && <p className={styles.pin}>{pin}</p>}</div>
      <ConfirmDialog
        open={renewing}
        title={t("cardTerminals.pin.renew.title")}
        body={t("cardTerminals.pin.renew.body")}
        confirmLabel={t("cardTerminals.pin.renew.confirm")}
        tone="accent"
        onCancel={() => setRenewing(false)}
        onConfirm={renew}
      />
    </div>
  );
}
