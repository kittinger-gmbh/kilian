import type { ReactNode } from "react";
import { appRoutes, type AppRouteTile } from "../../app/appRoutes";
import { IndexTile } from "../../components/IndexTile";
import { t, type MessageKey } from "../../i18n/de";
import { useSession } from "../../session/useSession";
import styles from "./AdminPage.module.css";
import { useActiveCount } from "./useActiveCount";
import { useCompanyComplete } from "./company/useCompanyComplete";

function Tile({ path, label, config }: { path: string; label: MessageKey; config: AppRouteTile }) {
  const count = useActiveCount(config.api, config.countAllTextKey !== undefined);
  const countText =
    count === null
      ? null
      : config.countAllTextKey
        ? t(config.countAllTextKey, { count })
        : t("adminTiles.count", { count });
  return <IndexTile to={path} icon={config.icon} title={t(label)} countText={countText} />;
}

/** "Firmendaten": the count line is the completeness of the company data, a warning text when incomplete. */
function CompanyTile({ path, label, icon }: { path: string; label: MessageKey; icon: ReactNode }) {
  const complete = useCompanyComplete();
  const countText =
    complete === null
      ? null
      : complete
        ? t("company.status.complete")
        : t("company.status.incomplete");
  return <IndexTile to={path} icon={icon} title={t(label)} countText={countText} />;
}

/** Index of the admin section: one tile per maintenance page the user may open. */
export function AdminPage() {
  const { hasPermission } = useSession();
  const tileRoutes = appRoutes.filter(
    (route) => route.nav?.section === "/admin" && route.tile && hasPermission(route.permission),
  );
  return (
    <>
      <h1>{t("nav.admin")}</h1>
      <ul className={styles.grid}>
        {tileRoutes.map((route) => (
          <li key={route.path}>
            {route.path === "/admin/firmendaten" ? (
              <CompanyTile path={route.path} label={route.nav!.label} icon={route.tile!.icon} />
            ) : (
              <Tile path={route.path} label={route.nav!.label} config={route.tile!} />
            )}
          </li>
        ))}
      </ul>
    </>
  );
}
