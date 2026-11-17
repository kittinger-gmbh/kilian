import { useEffect, useState, type ComponentType, type ReactNode } from "react";
import { t } from "../i18n/de";
import { AlertCircleIcon } from "./Icons";
import styles from "./ViewState.module.css";

/** The skeleton appears only when loading takes longer than this (kittinger.md 7.7). */
const SKELETON_DELAY_MS = 300;

type Common = { className?: string };

export type ViewStateProps =
  | (Common & {
      kind: "loading";
      text?: string;
      /** Bars of the skeleton. */
      lines?: number;
      /** `role="status"` on the text, where the call site announces the loading. */
      status?: boolean;
    })
  | (Common & {
      kind: "empty" | "noMatch";
      text: string;
      icon?: ComponentType<{ size?: number }>;
      /** The existing link or button of that state, if there is one. */
      action?: ReactNode;
      status?: boolean;
    })
  | (Common & {
      kind: "error";
      text: string;
      onRetry?: () => void;
      retryLabel?: string;
      /** Another button next to the retry button (for example "reset the filters"). */
      action?: ReactNode;
      /** `role="alert"` where the call site has it. */
      alert?: boolean;
    });

function Loading({
  text = t("loading"),
  lines = 3,
  status = false,
  className,
}: {
  text?: string;
  lines?: number;
  status?: boolean;
  className?: string;
}) {
  const [showSkeleton, setShowSkeleton] = useState(false);
  useEffect(() => {
    const timer = setTimeout(() => setShowSkeleton(true), SKELETON_DELAY_MS);
    return () => clearTimeout(timer);
  }, []);
  return (
    <div className={[styles.loading, className].filter(Boolean).join(" ")}>
      <p className={styles.loadingText} role={status ? "status" : undefined}>
        {text}
      </p>
      {showSkeleton && (
        <div className={styles.skeleton} aria-hidden="true">
          {Array.from({ length: lines }, (_, i) => (
            <span key={i} className={styles.bar} />
          ))}
        </div>
      )}
    </div>
  );
}

/**
 * The four states of a view (kittinger.md 7.7): loading, empty, no match and error. The loading text
 * stays visible; the skeleton only reserves space and shows activity.
 */
export function ViewState(props: ViewStateProps) {
  if (props.kind === "loading") return <Loading {...props} />;
  const className = [styles[props.kind], props.className].filter(Boolean).join(" ");
  if (props.kind === "error") {
    return (
      <div className={className} role={props.alert ? "alert" : undefined}>
        <span className={styles.errorIcon}>
          <AlertCircleIcon size={20} />
        </span>
        <div className={styles.errorBody}>
          <p className={styles.text}>{props.text}</p>
          {(props.onRetry || props.action) && (
            <div className={styles.actions}>
              {props.onRetry && (
                <button type="button" tabIndex={0} className={styles.retry} onClick={props.onRetry}>
                  {props.retryLabel ?? t("error.retry")}
                </button>
              )}
              {props.action}
            </div>
          )}
        </div>
      </div>
    );
  }
  const Icon = props.icon;
  return (
    <div className={className}>
      {Icon && (
        <span className={styles.icon}>
          <Icon size={32} />
        </span>
      )}
      <p className={styles.text} role={props.status ? "status" : undefined}>
        {props.text}
      </p>
      {props.action && <div className={styles.action}>{props.action}</div>}
    </div>
  );
}
