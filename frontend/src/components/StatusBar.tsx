import { useEffect, useState, type ReactNode } from "react";
import { t } from "../i18n/de";
import { AlertCircleIcon, AlertTriangleIcon, CheckCircleIcon, CloseIcon } from "./Icons";
import styles from "./StatusBar.module.css";

export type StatusTone = "success" | "warning" | "error";

/** A new object per message, so repeating the same text restarts the timer and is announced again. */
export interface StatusMessage {
  tone: StatusTone;
  /** Plain text, or text with a link (for example to the item that blocks an action). */
  text: ReactNode;
}

/** Successes disappear on their own after this long; warnings and errors stay until dismissed. */
export const STATUS_AUTO_DISMISS_MS = 6000;

interface StatusBarProps {
  message: StatusMessage | null;
  onDismiss: () => void;
}

const icons = {
  success: <CheckCircleIcon />,
  warning: <AlertTriangleIcon />,
  error: <AlertCircleIcon />,
};

interface MessageViewProps {
  message: StatusMessage;
  onDismiss: () => void;
}

/**
 * One message. A success leaves after STATUS_AUTO_DISMISS_MS, but the timer waits while the pointer
 * is over the message or the focus is inside it and starts again when both have left. The state
 * lives here, so it is gone with the message and cannot leak into the next one.
 */
function MessageView({ message, onDismiss }: MessageViewProps) {
  const { tone } = message;
  const [hovered, setHovered] = useState(false);
  const [focused, setFocused] = useState(false);
  const waiting = hovered || focused;

  useEffect(() => {
    if (tone !== "success" || waiting) {
      return;
    }
    const timer = window.setTimeout(onDismiss, STATUS_AUTO_DISMISS_MS);
    return () => window.clearTimeout(timer);
  }, [message, tone, waiting, onDismiss]);

  return (
    <div
      className={styles.message}
      data-tone={tone}
      onMouseEnter={() => setHovered(true)}
      onMouseLeave={() => setHovered(false)}
      onFocus={() => setFocused(true)}
      onBlur={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget as Node | null)) {
          setFocused(false);
        }
      }}
    >
      <span className={styles.icon}>{icons[tone]}</span>
      <span className={styles.text}>{message.text}</span>
      <button
        type="button"
        tabIndex={0}
        className={styles.close}
        aria-label={t("common.statusBar.close")}
        title={t("common.statusBar.close")}
        onClick={onDismiss}
      >
        <CloseIcon size={20} />
      </button>
    </div>
  );
}

/**
 * Feedback bar fixed to the bottom of the viewport. Both live regions are always in the DOM
 * (empty when idle) so assistive technology announces content changes: successes in a polite
 * `role="status"`, warnings and errors in an assertive `role="alert"`.
 */
export function StatusBar({ message, onDismiss }: StatusBarProps) {
  const render = (tone: StatusTone) =>
    message?.tone === tone && <MessageView message={message} onDismiss={onDismiss} />;

  return (
    <div className={styles.bar} data-status-active={message ? "" : undefined}>
      <div role="status" className={styles.region}>
        {render("success")}
      </div>
      <div role="alert" className={styles.region}>
        {render("warning") || render("error")}
      </div>
    </div>
  );
}
