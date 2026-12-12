import type {
  HistoryChange,
  HistoryEntry,
  HistoryFormat,
  HistoryValue,
} from "../../components/HistoryList";
import { t } from "../../i18n/de";
import { formatQuantity, formatSignedQuantity } from "../../lib/formatQuantity";
import { movementName } from "./movementName";
import type { MovementType } from "./types";

/** A named reference inside a history value (vendor, location, reason, article, revert). */
interface Named {
  id?: string;
  name: string;
}

/** One count of a delivery line, or the change of a correction line, as the history stores it. */
interface LineSnapshot {
  article?: Named | null;
  location?: Named | null;
  quantity?: number;
  enteredAs?: string;
  counts?: { location: Named; quantity: number }[];
}

const isObject = (value: HistoryValue): value is Record<string, unknown> =>
  typeof value === "object" && value !== null && !Array.isArray(value);

/** The quantities of a snapshot as text: "Regal 12, Keller 0" (deliveries), "Regal +2" (corrections), "3" (transfers). */
function quantitiesOf(snapshot: LineSnapshot): string {
  if (snapshot.counts) {
    return snapshot.counts
      .map((count) => `${count.location.name} ${formatQuantity(count.quantity)}`)
      .join(", ");
  }
  if (snapshot.quantity === undefined) return "";
  if (snapshot.location) {
    return `${snapshot.location.name} ${formatSignedQuantity(snapshot.quantity)}`;
  }
  return formatQuantity(snapshot.quantity);
}

/** The line entries: "Artikel hinzugefügt", "Artikel entfernt" and the change of a line's quantities. */
function lineText(change: HistoryChange): string | undefined {
  if (change.field !== "line") return undefined;
  const oldSnapshot = isObject(change.old) ? (change.old as LineSnapshot) : null;
  const newSnapshot = isObject(change.new) ? (change.new as LineSnapshot) : null;
  const name = (newSnapshot ?? oldSnapshot)?.article?.name ?? "";
  if (oldSnapshot === null && newSnapshot !== null) {
    return t("stock.details.history.lineAdded", { name, quantities: quantitiesOf(newSnapshot) });
  }
  if (oldSnapshot !== null && newSnapshot === null) {
    return t("stock.details.history.lineRemoved", { name });
  }
  return t("stock.details.history.lineChanged", {
    name,
    old: quantitiesOf(oldSnapshot ?? {}),
    new: quantitiesOf(newSnapshot ?? {}),
  });
}

/** Names of the header values: a single reference shows its name, a list of locations its names joined. */
function formatValue(field: string, value: HistoryValue): string {
  if (value === null) return "";
  if (Array.isArray(value)) {
    return value.map((item) => (isObject(item) ? String(item.name) : String(item))).join(", ");
  }
  if (isObject(value)) {
    // The movement a revert draft reverts: named by type and creation time, not by a name.
    if (
      field === "reverts" &&
      typeof value.type === "string" &&
      typeof value.createdAt === "string"
    ) {
      return movementName(value.type as MovementType, value.createdAt);
    }
    return String(value.name ?? "");
  }
  if (field === "totalQuantity" && typeof value === "number") {
    return formatQuantity(value);
  }
  return String(value);
}

/** Field labels and value formatting of the movement history (details page, US7). */
export const movementHistoryFormat: HistoryFormat = {
  fieldLabels: {
    vendor: t("stock.details.history.field.vendor"),
    locations: t("stock.details.history.field.locations"),
    sourceLocation: t("stock.details.history.field.sourceLocation"),
    destinationLocation: t("stock.details.history.field.destinationLocation"),
    reason: t("stock.details.history.field.reason"),
    reverts: t("stock.details.history.field.reverts"),
    lineCount: t("stock.details.history.field.lineCount"),
    totalQuantity: t("stock.details.history.field.totalQuantity"),
  },
  formatValue: formatValue,
  formatLine: (_entry: HistoryEntry, change: HistoryChange) => lineText(change),
  eventLabel: (event) =>
    event === "Deleted" || event === "Finalized"
      ? t(`stock.details.history.event.${event}`)
      : t(`common.history.event.${event}`),
};
