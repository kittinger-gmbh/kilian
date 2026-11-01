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
