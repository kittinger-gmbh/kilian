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
}: RowActionButtonProps) {
  const reasonId = useId();
  const reason = disabled ? disabledReason : undefined;
  return (
    <>
      <button
        ref={buttonRef}
        type="button"
        className={styles.button}
        data-tone={tone}
        aria-label={label}
        title={reason ?? label}
        aria-disabled={disabled ? "true" : undefined}
        aria-describedby={reason ? reasonId : undefined}
        data-disabled={disabled ? "true" : undefined}
        onClick={disabled ? undefined : onClick}
      >
        {icon}
      </button>
      {reason && (
        <span id={reasonId} className={styles.visuallyHidden}>
          {reason}
        </span>
      )}
    </>
  );
}
