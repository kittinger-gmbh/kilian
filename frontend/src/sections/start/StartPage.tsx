import { useEffect, useState } from "react";
import { useResourceApi } from "../../api/useResourceApi";
import { IndexTile } from "../../components/IndexTile";
import {
  ArrowsLeftRightIcon,
  CashRegisterIcon,
  ListIcon,
  PackageIcon,
  SlidersIcon,
} from "../../components/Icons";
import { t } from "../../i18n/de";
import { useSession } from "../../session/sessionContext";
import { PrinterCard } from "./PrinterCard";
import { CardTerminalCard } from "./CardTerminalCard";
import styles from "./StartPage.module.css";

/** The open count of the movement list, or `null` while it loads (and when it cannot be read: the tile keeps its line). */
function useOpenCount(enabled: boolean): number | null {
  const { api } = useResourceApi("/api/stock-movements");
  const [count, setCount] = useState<number | null>(null);
  useEffect(() => {
    if (!enabled) return;
    let cancelled = false;
    api.getJson<{ count: number }>("/api/stock-movements/open-count").then(
      (answer) => {
        if (!cancelled) setCount(Number(answer.count));
      },
      () => {
        if (!cancelled) setCount(null);
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api, enabled]);
  return count;
}

/** Whether an active location exists; `null` while it is not known (the entry tiles then show their normal line). */
function useHasActiveLocation(enabled: boolean): boolean | null {
  const { api } = useResourceApi("/api/stock-locations");
  const [active, setActive] = useState<boolean | null>(null);
  useEffect(() => {
    if (!enabled) return;
    let cancelled = false;
    api.getJson<{ isActive: boolean }[]>("/api/stock-locations").then(
      (locations) => {
        if (!cancelled) setActive(locations.some((location) => location.isActive));
      },
      () => {
        if (!cancelled) setActive(null);
      },
    );
    return () => {
      cancelled = true;
    };
  }, [api, enabled]);
  return active;
}

/**
 * The start page: the welcome line and the tiles of the stock sections (sidebar order), only those the person may open. The entry
 * tiles say so when no active location exists; the movement tile shows the number of open drafts.
 */
export function StartPage() {
  const { user, hasPermission } = useSession();
  const canSell = hasPermission("sections.pos.view");
  const canEnter = hasPermission("stockMovements.edit");
  const canList = hasPermission("stockMovements.view");
  const openCount = useOpenCount(canList);
  const hasLocation = useHasActiveLocation(canEnter);
  const noLocation = canEnter && hasLocation === false;
  const canPrinters = hasPermission("printers.view");
  const canTerminals = hasPermission("cardTerminals.view");

  const openText =
    openCount === null
      ? null
      : openCount === 0
        ? t("stock.tile.openNone")
        : openCount === 1
          ? t("stock.tile.open.one")
          : t("stock.tile.open.other", { count: openCount });

  return (
    <div className={styles.page}>
      <h1>{t("start.welcome", { name: user.displayName })}</h1>
      <div className={styles.grid}>
        {canSell && (
          <IndexTile
            to="/kassa"
            icon={<CashRegisterIcon size={32} />}
            title={t("nav.pos")}
            countText={t("pos.start.tile")}
          />
        )}
        {canEnter && (
          <IndexTile
            to="/start/lieferung"
            icon={<PackageIcon size={32} />}
            title={t("nav.start.delivery")}
            countText={noLocation ? t("stock.noLocations") : t("stock.tile.delivery")}
            muted={noLocation}
          />
        )}
        {canEnter && (
          <IndexTile
            to="/start/umlagern"
            icon={<ArrowsLeftRightIcon size={32} />}
            title={t("nav.start.transfer")}
            countText={noLocation ? t("stock.noLocations") : t("stock.tile.transfer")}
            muted={noLocation}
          />
        )}
        {canEnter && (
          <IndexTile
            to="/start/korrektur"
            icon={<SlidersIcon size={32} />}
            title={t("nav.start.correction")}
            countText={noLocation ? t("stock.noLocations") : t("stock.tile.correction")}
            muted={noLocation}
          />
        )}
        {canList && (
          <IndexTile
            to="/start/lagerbewegungen"
            icon={<ListIcon size={32} />}
            title={t("nav.start.movements")}
            countText={openText}
          />
        )}
      </div>
      {(canPrinters || canTerminals) && (
        <div className={styles.status}>
          {canPrinters && <PrinterCard />}
          {canTerminals && <CardTerminalCard />}
        </div>
      )}
    </div>
  );
}
