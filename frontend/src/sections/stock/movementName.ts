import { formatDate, formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import type { ListedMovementType } from "./types";

/** The name of a movement: "{Typ} vom {dd.MM.yyyy}, {HH:mm}" from its creation time (a movement has no number). */
export function movementName(type: ListedMovementType, createdAt: string): string {
  return t("stock.title.draft", {
    type: t(`stock.type.${type}`),
    date: formatDate(createdAt),
    time: formatTime(createdAt),
  });
}

/** The fields of a movement that name it; list items and references both carry them. */
export interface MovementNameSource {
  type: ListedMovementType;
  createdAt: string;
  effectiveAt?: string | null;
  inventoryRun?: unknown;
}

/**
 * The name of a movement from a reference: an inventory booking (`inventoryRun` set) is named "Korrektur vom {effectiveAt}"
 * by its effective time, every other movement as `movementName` by its creation time.
 */
export function movementRefName(ref: MovementNameSource): string {
  if (ref.inventoryRun && ref.effectiveAt) {
    return movementName("correction", ref.effectiveAt);
  }
  return movementName(ref.type, ref.createdAt);
}
