import { t } from "../../i18n/de";
import type { EditorLine, EditorState } from "./movementDocument";
import type { MovementType } from "./types";

/** The id of the visible "no main EAN" hint of a line. */
export function eanHintId(line: EditorLine): string {
  return `${line.id}-no-ean`;
}

/** The typed text of a field. */
export function lineValue(type: MovementType, line: EditorLine, column: string): string {
  if (type === "delivery") return line.counts[column] ?? "";
  if (type === "correction" && column === "newCount") return line.newCount;
  return line.quantity;
}

/** The header cells between the article and the actions, per type. */
export function columnHeaders(
  state: EditorState,
  locationName: (id: string) => string,
): { key: string; label: string; numeric: boolean }[] {
  switch (state.type) {
    case "delivery":
      return [
        ...state.locationIds.map((id) => ({ key: id, label: locationName(id), numeric: true })),
        { key: "total", label: t("stock.lines.column.total"), numeric: true },
      ];
    case "transfer":
      return [
        {
          key: "stock",
          label: t("stock.lines.column.stockAt", {
            location: locationName(state.sourceLocationId),
          }),
          numeric: true,
        },
        { key: "quantity", label: t("stock.lines.column.quantity"), numeric: true },
      ];
    case "correction":
      return [
        { key: "location", label: t("stock.lines.column.location"), numeric: false },
        { key: "stock", label: t("stock.lines.column.stock"), numeric: true },
        { key: "newCount", label: t("stock.lines.column.newCount"), numeric: true },
        { key: "quantity", label: t("stock.lines.column.change"), numeric: true },
      ];
  }
}

/** The fields of a phone card, in order: inputs with their label, or read-only values. */
export function cardFields(
  state: EditorState,
  line: EditorLine,
  locationName: (id: string) => string,
  stockText: (value: number | null) => string,
): { key: string; label: string; input: boolean; value?: string }[] {
  switch (state.type) {
    case "delivery":
      return state.locationIds.map((id) => ({
        key: id,
        label: locationName(id),
        input: true,
      }));
    case "transfer":
      return [
        {
          key: "stock",
          label: t("stock.lines.column.stockAt", {
            location: locationName(state.sourceLocationId),
          }),
          input: false,
          value: stockText(line.available),
        },
        { key: "quantity", label: t("stock.lines.column.quantity"), input: true },
      ];
    case "correction":
      return [
        {
          key: "location",
          label: t("stock.lines.column.location"),
          input: false,
          value: locationName(line.locationId),
        },
        {
          key: "stock",
          label: t("stock.lines.column.stock"),
          input: false,
          value: stockText(line.available),
        },
        { key: "newCount", label: t("stock.lines.column.newCount"), input: true },
        { key: "quantity", label: t("stock.lines.column.change"), input: true },
      ];
  }
}

/** The accessible name of a field. */
export function fieldLabel(
  type: MovementType,
  column: string,
  articleName: string,
  locationName: (id: string) => string,
): string {
  if (type === "delivery") {
    return t("stock.lines.count", { location: locationName(column), article: articleName });
  }
  if (column === "newCount") return t("stock.lines.newCount", { article: articleName });
  if (type === "transfer") return t("stock.lines.quantity", { article: articleName });
  return t("stock.lines.change", { article: articleName });
}

/** The first field of a line, which the focus goes to. */
export function firstColumn(
  type: MovementType,
  locationIds: readonly string[],
): string | undefined {
  switch (type) {
    case "delivery":
      return locationIds[0];
    case "transfer":
      return "quantity";
    case "correction":
      return "newCount";
  }
}
