import type { ReactNode } from "react";
import {
  BookIcon,
  BookmarkIcon,
  CashRegisterIcon,
  CreditCardIcon,
  ListIcon,
  MapPinIcon,
  PercentIcon,
  PrinterIcon,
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
  /** Every item counts (items without `isActive`), with its own count text. */
  countAll?: { textKey: MessageKey };
}

/** Icon and count of the admin sidebar links, by link path; the links themselves come from `sections`. */
const tiles: Record<string, TileConfig> = {
  "/admin/lieferanten": {
    icon: <TruckIcon size={32} />,
    api: "/api/vendors",
  },
  "/admin/steuersaetze": {
    icon: <PercentIcon size={32} />,
    api: "/api/tax-rates",
  },
  "/admin/konten": {
    icon: <BookIcon size={32} />,
    api: "/api/proceeds-accounts",
  },
  "/admin/kassen": {
    icon: <CashRegisterIcon size={32} />,
    api: "/api/registers",
  },
  "/admin/kartenterminals": {
    icon: <CreditCardIcon size={32} />,
    api: "/api/card-terminals",
  },
  "/admin/kategorien": {
    icon: <TagIcon size={32} />,
    api: "/api/categories",
  },
  "/admin/lagerorte": {
    icon: <MapPinIcon size={32} />,
    api: "/api/stock-locations",
  },
  "/admin/bewegungsgruende": {
    icon: <BookmarkIcon size={32} />,
    api: "/api/movement-reasons",
  },
  "/admin/drucker": {
    icon: <PrinterIcon size={32} />,
    api: "/api/printers",
    countAll: { textKey: "printers.tile.count" },
  },
  "/admin/rabattstufen": {
    icon: <PercentIcon size={32} />,
    api: "/api/discount-levels",
    countAll: { textKey: "discountLevels.tileCount" },
  },
  "/admin/kunden-aufbewahrung": {
    icon: <ListIcon size={32} />,
    api: "/api/customers/retention-due",
    countAll: { textKey: "customers.retention.tileCount" },
  },
};

function Tile({ path, label, config }: { path: string; label: MessageKey; config: TileConfig }) {
  const count = useActiveCount(config.api, config.countAll !== undefined);
  const countText =
    count === null
      ? null
      : config.countAll
        ? t(config.countAll.textKey, { count })
        : t("adminTiles.count", { count });
  return <IndexTile to={path} icon={config.icon} title={t(label)} countText={countText} />;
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
