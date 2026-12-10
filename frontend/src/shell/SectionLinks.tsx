import { Link, matchPath, useLocation } from "react-router";
import { t } from "../i18n/de";
import { useSession } from "../session/useSession";
import { sections, type SectionLink } from "./sections";
import styles from "./SectionLinks.module.css";

/**
 * The path of the link that is current for `pathname`: the most specific link whose path contains
 * it, so "Neuer Artikel" (`…/artikel/neu`) wins over "Artikelliste" (`…/artikel`).
 */
function currentLinkPath(links: readonly SectionLink[], pathname: string): string | undefined {
  let current: string | undefined;
  for (const link of links) {
    const matches = matchPath({ path: link.path, end: false }, pathname) !== null;
    if (matches && (current === undefined || link.path.length > current.length)) {
      current = link.path;
    }
  }
  return current;
}

/**
 * The links of the section the current location belongs to, filtered by permission. The register links of
 * "Kassa" (`:id` in their path) are filled with the register of the current location and are shown only inside a
 * register, so the selection page has none.
 */
export function useSectionLinks(): SectionLink[] {
  const { pathname } = useLocation();
  const { hasPermission } = useSession();
  const section = sections.find((item) => matchPath({ path: item.path, end: false }, pathname));
  const registerId = matchPath({ path: "/kassa/:id", end: false }, pathname)?.params.id;
  if (section?.path === "/kassa" && registerId === undefined) {
    return [];
  }
  return (section?.links ?? [])
    .filter((link) => hasPermission(link.requiredPermission))
    .map((link) => ({ ...link, path: link.path.replace(":id", registerId ?? "") }));
}

interface SectionLinksProps {
  links: readonly SectionLink[];
  /** Called after a link was chosen (the phone menu closes itself). */
  onNavigate?: () => void;
  /** Indented sub-entries of a parent entry (phone menu). */
  nested?: boolean;
}

export function SectionLinks({ links, onNavigate, nested }: SectionLinksProps) {
  const { pathname } = useLocation();
  if (links.length === 0) {
    return null;
  }
  // Not NavLink: it would mark every link whose path is a prefix of the location as current.
  const current = currentLinkPath(links, pathname);
  return (
    <ul className={nested ? `${styles.list} ${styles.nested}` : styles.list}>
      {links.map((link) => {
        const isCurrent = link.path === current;
        return (
          <li key={link.path}>
            <Link
              to={link.path}
              state={link.state}
              onClick={onNavigate}
              aria-current={isCurrent ? "page" : undefined}
              className={isCurrent ? `${styles.link} ${styles.active}` : styles.link}
            >
              {t(link.label)}
            </Link>
          </li>
        );
      })}
    </ul>
  );
}
