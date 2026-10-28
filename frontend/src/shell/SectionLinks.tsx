import { NavLink, matchPath, useLocation } from "react-router";
import { t } from "../i18n/de";
import { useSession } from "../session/useSession";
import { sections, type SectionLink } from "./sections";
import styles from "./SectionLinks.module.css";

/** The links of the section the current location belongs to, filtered by permission. */
export function useSectionLinks(): SectionLink[] {
  const { pathname } = useLocation();
  const { hasPermission } = useSession();
  const section = sections.find((item) => matchPath({ path: item.path, end: false }, pathname));
  return (section?.links ?? []).filter((link) => hasPermission(link.requiredPermission));
}

interface SectionLinksProps {
  links: readonly SectionLink[];
  /** Called after a link was chosen (the phone menu closes itself). */
  onNavigate?: () => void;
  /** Indented sub-entries of a parent entry (phone menu). */
  nested?: boolean;
}

export function SectionLinks({ links, onNavigate, nested }: SectionLinksProps) {
  if (links.length === 0) {
    return null;
  }
  return (
    <ul className={nested ? `${styles.list} ${styles.nested}` : styles.list}>
      {links.map((link) => (
        <li key={link.path}>
          <NavLink
            to={link.path}
            onClick={onNavigate}
            className={({ isActive }) =>
              isActive ? `${styles.link} ${styles.active}` : styles.link
            }
          >
            {t(link.label)}
          </NavLink>
        </li>
      ))}
    </ul>
  );
}
