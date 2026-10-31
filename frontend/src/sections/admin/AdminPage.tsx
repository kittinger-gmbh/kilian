import type { ReactNode } from "react";
import {
  BookIcon,
  BookmarkIcon,
  MapPinIcon,
  PercentIcon,
  TagIcon,
  TruckIcon,
} from "../../components/Icons";
import { IndexTile } from "../../components/IndexTile";
import { t, type MessageKey } from "../../i18n/de";
import { useSession } from "../../session/useSession";
import { sections } from "../../shell/sections";
import styles from "./AdminPage.module.css";
import { useActiveCount } from "./useActiveCount";

interface TileConfig {
  icon: ReactNode;
  /** List endpoint whose active items are counted. */
  api: string;
  one: MessageKey;
  other: MessageKey;
}

/** Icon and count of the admin sidebar links, by link path; the links themselves come from `sections`. */
const tiles: Record<string, TileConfig> = {
  "/admin/lieferanten": {
    icon: <TruckIcon size={32} />,
    api: "/api/vendors",
    one: "adminTiles.vendors.one",
    other: "adminTiles.vendors.other",
  },
  "/admin/steuersaetze": {
    icon: <PercentIcon size={32} />,
    api: "/api/tax-rates",
    one: "adminTiles.taxRates.one",
    other: "adminTiles.taxRates.other",
  },
  "/admin/erloeskonten": {
    icon: <BookIcon size={32} />,
    api: "/api/proceeds-accounts",
    one: "adminTiles.proceedsAccounts.one",
    other: "adminTiles.proceedsAccounts.other",
  },
  "/admin/kategorien": {
    icon: <TagIcon size={32} />,
    api: "/api/categories",
    one: "adminTiles.categories.one",
    other: "adminTiles.categories.other",
  },
  "/admin/lagerorte": {
    icon: <MapPinIcon size={32} />,
    api: "/api/stock-locations",
    one: "adminTiles.stockLocations.one",
    other: "adminTiles.stockLocations.other",
  },
  "/admin/bewegungsgruende": {
    icon: <BookmarkIcon size={32} />,
    api: "/api/movement-reasons",
    one: "adminTiles.movementReasons.one",
    other: "adminTiles.movementReasons.other",
  },
};

function Tile({ path, label, config }: { path: string; label: MessageKey; config: TileConfig }) {
  const count = useActiveCount(config.api);
  return (
    <IndexTile
      to={path}
      icon={config.icon}
      title={t(label)}
      countText={count === null ? null : count === 1 ? t(config.one) : t(config.other, { count })}
    />
  );
}

/** Index of the admin section: one tile per maintenance page the user may open. */
export function AdminPage() {
  const { hasPermission } = useSession();
  const links = (sections.find((section) => section.path === "/admin")?.links ?? []).filter(
    (link) => hasPermission(link.requiredPermission) && tiles[link.path] !== undefined,
  );
  return (
    <>
      <h1>{t("nav.admin")}</h1>
      <ul className={styles.grid}>
        {links.map((link) => (
          <li key={link.path}>
            <Tile path={link.path} label={link.label} config={tiles[link.path]!} />
          </li>
        ))}
      </ul>
    </>
  );
}
