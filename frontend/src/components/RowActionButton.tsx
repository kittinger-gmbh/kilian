import { useId, type ReactNode, type Ref } from "react";
import styles from "./RowActionButton.module.css";

export type ActionTone = "info" | "accent" | "success" | "danger" | "neutral";

interface RowActionButtonProps {
  /** Accessible name and tooltip (the same text). */
  label: string;
  tone: ActionTone;
  icon: ReactNode;
  onClick: () => void;
  buttonRef?: Ref<HTMLButtonElement>;
  /** Unavailable: `aria-disabled`, still focusable, `disabledReason` as tooltip and description. */
  disabled?: boolean;
  disabledReason?: string;
  /** A visible hint elsewhere on the page that describes the button (its `id`); replaces the hidden reason text. */
  describedBy?: string;
}

/** 44x44 icon-only button; the tone colour is reinforced by the icon shape and the name. */
export function RowActionButton({
  label,
  tone,
  icon,
  onClick,
  buttonRef,
  disabled = false,
  disabledReason,
  describedBy,
}: RowActionButtonProps) {
  const reasonId = useId();
  const reason = disabled ? disabledReason : undefined;
  // A visible hint is the description; without one the reason is read from a visually hidden span.
  const description = describedBy ?? (reason ? reasonId : undefined);
  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        tabIndex={0}
        className={styles.button}
        data-tone={tone}
        aria-label={label}
        title={reason ?? label}
        aria-disabled={disabled ? "true" : undefined}
        aria-describedby={description}
        data-disabled={disabled ? "true" : undefined}
        onClick={disabled ? undefined : onClick}
      >
        {icon}
      </button>
      {reason && !describedBy && (
        <span id={reasonId} className={styles.visuallyHidden}>
          {reason}
        </span>
      )}
    </>
  );
}
