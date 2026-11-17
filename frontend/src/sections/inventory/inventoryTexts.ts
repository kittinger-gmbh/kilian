import type { BadgeTone } from "../../components/Badge";
import { t } from "../../i18n/de";
import type { InventoryRunRef, InventoryStatus } from "./types";

/** `yyyy-MM-dd` as `dd.MM.yyyy`, without a time zone conversion (a Stichtag is a calendar day). */
export function formatCalendarDate(isoDate: string): string {
  const [year, month, day] = isoDate.split("-");
  return `${day}.${month}.${year}`;
}

/** The name of a run: "Inventur {Lagerort} zum {dd.MM.yyyy}". */
export function runName(run: Pick<InventoryRunRef, "location" | "inventoryDate">): string {
  return t("inventory.runName", {
    location: run.location.name,
    date: formatCalendarDate(run.inventoryDate),
  });
}

/** The badge tone of a run status: open is info, closed neutral, booked success. */
export function statusTone(status: InventoryStatus): BadgeTone {
  const tones: Record<InventoryStatus, BadgeTone> = {
    open: "info",
    closed: "neutral",
    booked: "success",
  };
  return tones[status];
}

/** "Offen", "Geschlossen" or "Ausgebucht". */
export function statusLabel(status: InventoryStatus): string {
  return t(`inventory.status.${status}`);
}
