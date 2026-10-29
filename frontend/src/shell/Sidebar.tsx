import type { ReactNode } from "react";
import { t } from "../i18n/de";
import { useIsPhone } from "./useIsPhone";
import { VersionLabel } from "./VersionLabel";
import styles from "./Sidebar.module.css";

/**
 * Desktop (>= 768 px): `<aside aria-label="Aktionen">` with the section's actions. Phone: renders
 * nothing; the section's links appear as sub-entries of their section in the burger menu.
 */
interface SidebarProps {
  children?: ReactNode;
}

export function Sidebar({ children }: SidebarProps) {
  const phone = useIsPhone();
  if (phone) {
    return null;
  }
  return (
    <aside className={styles.aside} aria-label={t("sidebar.label")}>
      <div>{children}</div>
      <VersionLabel />
    </aside>
  );
}
