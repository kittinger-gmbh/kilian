import { Link } from "react-router";
import { t } from "../../../i18n/de";
import { useSession } from "../../../session/sessionContext";
import styles from "./RegisterTabs.module.css";

/**
 * The tabs of a register's pages, "Stammdaten" and "Fiskalisierung", as links with `aria-current="page"` on the
 * current one (guidelines 3l). Users without `fiscal.manage` see no tab bar (ui-routes.md "Tabs").
 */
export function RegisterTabs({
  registerId,
  current,
}: {
  registerId: string;
  current: "master" | "fiscal";
}) {
  const { hasPermission } = useSession();
  if (!hasPermission("fiscal.manage")) {
    return null;
  }
  const base = `/admin/kassen/${encodeURIComponent(registerId)}`;
  return (
    <nav aria-label={t("fiscal.tabs.label")}>
      <ul className={styles.tabs}>
        <li>
          <Link
            to={base}
            className={styles.tab}
            aria-current={current === "master" ? "page" : undefined}
          >
            {t("registers.tab.master")}
          </Link>
        </li>
        <li>
          <Link
            to={`${base}/fiskalisierung`}
            className={styles.tab}
            aria-current={current === "fiscal" ? "page" : undefined}
          >
            {t("registers.tab.fiscal")}
          </Link>
        </li>
      </ul>
    </nav>
  );
}
