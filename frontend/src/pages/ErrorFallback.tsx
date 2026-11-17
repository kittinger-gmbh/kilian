import { t } from "../i18n/de";
import { ErrorVersion } from "../shell/VersionLabel";
import styles from "./ErrorFallback.module.css";

export type ErrorFallbackVariant = "network" | "unexpected" | "signInFailed";

interface ErrorFallbackProps {
  variant: ErrorFallbackVariant;
  /** Shown as Fehler-ID for `unexpected` and `signInFailed`. */
  traceId?: string;
  /** Action of the button: `error.retry` for network and unexpected, `auth.signInAgain` for signInFailed. */
  onAction?: () => void;
}

export function ErrorFallback({ variant, traceId, onAction }: ErrorFallbackProps) {
  const isNetwork = variant === "network";
  const title = isNetwork ? t("error.network.title") : t("error.unexpected.title");
  const body = isNetwork
    ? t("error.network.body")
    : t("error.unexpected.body", { traceId: traceId ?? "-" });
  const actionLabel = variant === "signInFailed" ? t("auth.signInAgain") : t("error.retry");

  return (
    <div className={styles.page} role="alert">
      <h1>{title}</h1>
      <p>{body}</p>
      <ErrorVersion />
      {onAction && (
        <button type="button" tabIndex={0} className={styles.button} onClick={onAction}>
          {actionLabel}
        </button>
      )}
    </div>
  );
}
