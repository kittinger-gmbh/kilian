import type { ReactNode } from "react";
import styles from "./Badge.module.css";

export type BadgeTone = "neutral" | "info" | "success" | "warning" | "danger" | "accent";

/** A short status next to a name (kittinger.md 7.4). The text is the status; the tone only helps scanning. */
export function Badge({
  tone = "neutral",
  className,
  children,
}: {
  tone?: BadgeTone;
  /** For the position next to a name (margin); never for the look. */
  className?: string;
  children: ReactNode;
}) {
  const classes = [styles.badge, styles[tone], className].filter(Boolean).join(" ");
  return <span className={classes}>{children}</span>;
}
