import type { ReactNode, Ref } from "react";
import styles from "./RowActionButton.module.css";

export type ActionTone = "info" | "accent" | "success" | "danger";

interface RowActionButtonProps {
  /** Accessible name and tooltip (the same text). */
  label: string;
  tone: ActionTone;
  icon: ReactNode;
  onClick: () => void;
  buttonRef?: Ref<HTMLButtonElement>;
}

/** 44x44 icon-only button; the tone colour is reinforced by the icon shape and the name. */
export function RowActionButton({ label, tone, icon, onClick, buttonRef }: RowActionButtonProps) {
  return (
    <button
      ref={buttonRef}
      type="button"
      className={styles.button}
      data-tone={tone}
      aria-label={label}
      title={label}
      onClick={onClick}
    >
      {icon}
    </button>
  );
}
