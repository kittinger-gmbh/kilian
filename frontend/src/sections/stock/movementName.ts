import type { components } from "../../api/schema";
import { formatDate, formatTime } from "../../components/formatStamp";
import { t } from "../../i18n/de";
import type { MovementType } from "./types";

/** The name of a movement: "{Typ} vom {dd.MM.yyyy}, {HH:mm}" from its creation time (a movement has no number). */
export function movementName(type: MovementType, createdAt: string): string {
  return t("stock.title.draft", {
    type: t(`stock.type.${type}`),
    date: formatDate(createdAt),
    time: formatTime(createdAt),
  });
}

type MovementRef = components["schemas"]["MovementRef"];

/**
 * The name of a movement from a reference: an inventory booking (`inventoryRun` set) is named "Korrektur vom {effectiveAt}"
 * by its effective time, every other movement as `movementName` by its creation time.
 */
export function movementRefName(
  ref: Pick<MovementRef, "type" | "createdAt" | "effectiveAt" | "inventoryRun">,
): string {
  if (ref.inventoryRun && ref.effectiveAt) {
    return movementName("correction", ref.effectiveAt);
  }
  return movementName(ref.type, ref.createdAt);
}
