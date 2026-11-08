import { useEffect, type ReactNode } from "react";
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

/**
 * Feedback bar fixed to the bottom of the viewport. Both live regions are always in the DOM
 * (empty when idle) so assistive technology announces content changes: successes in a polite
 * `role="status"`, warnings and errors in an assertive `role="alert"`.
 */
export function StatusBar({ message, onDismiss }: StatusBarProps) {
  useEffect(() => {
    if (message?.tone !== "success") {
      return;
    }
    const timer = window.setTimeout(onDismiss, STATUS_AUTO_DISMISS_MS);
    return () => window.clearTimeout(timer);
  }, [message, onDismiss]);

  const render = (tone: StatusTone) =>
    message?.tone === tone && (
      <div className={styles.message} data-tone={tone}>
        <span className={styles.icon}>{icons[tone]}</span>
        <span className={styles.text}>{message.text}</span>
        <button
          type="button"
          className={styles.close}
          aria-label={t("common.statusBar.close")}
          title={t("common.statusBar.close")}
          onClick={onDismiss}
        >
          <CloseIcon size={20} />
        </button>
      </div>
    );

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
