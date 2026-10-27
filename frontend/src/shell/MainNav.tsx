import { NavLink } from "react-router";
import { t } from "../i18n/de";
import { useSession } from "../session/useSession";
import { sections } from "./sections";
import styles from "./MainNav.module.css";

interface MainNavProps {
  /** "tabs" is the desktop strip; "menu" is the vertical list inside the phone menu. */
  variant?: "tabs" | "menu";
  /** Called after a link was chosen (the phone menu closes itself). */
  onNavigate?: () => void;
}

export function MainNav({ variant = "tabs", onNavigate }: MainNavProps) {
  const { hasPermission } = useSession();
  const visible = sections.filter((section) => hasPermission(section.requiredPermission));
  return (
    <nav
      className={`${styles.nav} ${variant === "menu" ? styles.menu : ""}`}
      aria-label={t("nav.label")}
    >
      <ul className={styles.list}>
        {visible.map((item) => (
          <li key={item.path} className={styles.item}>
            <NavLink
              to={item.path}
              onClick={onNavigate}
              className={({ isActive }) =>
                isActive ? `${styles.link} ${styles.active}` : styles.link
              }
            >
              {t(item.label)}
            </NavLink>
          </li>
        ))}
      </ul>
    </nav>
  );
}
