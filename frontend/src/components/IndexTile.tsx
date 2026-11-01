import type { ReactNode } from "react";
import { Link } from "react-router";
import styles from "./IndexTile.module.css";

interface IndexTileProps {
  to: string;
  icon: ReactNode;
  title: string;
  /** The line below the title; `null` while it is not known yet (the line keeps its height). */
  countText: string | null;
  /** The line is a note rather than a count (for example "Noch kein Lagerort angelegt"); it reads the same, only the colour differs. */
  muted?: boolean;
}

/** A tile of an index page (Start, Admin): icon, title and a count line. */
export function IndexTile({ to, icon, title, countText, muted = false }: IndexTileProps) {
  return (
    <Link to={to} className={styles.tile}>
      <span className={styles.icon}>{icon}</span>
      <span className={styles.title}>{title}</span>
      <span
        className={muted ? `${styles.count} ${styles.muted}` : styles.count}
        data-testid="index-tile-count"
      >
        {countText ?? ""}
      </span>
    </Link>
  );
}
