import {
  readCell,
  quantityText,
  signedText,
  type EditorLine,
  type EditorState,
  type HeaderPatch,
} from "./movementDocument";
import type { EditableMovementType } from "./types";

/**
 * The changes of the movement editor's document (header and lines). Pure: the editor applies them synchronously to the state it
 * hands to autosave (research R4), so the same action always gives the same document.
 */
export type MovementEditorAction =
  /** The header changed (vendor, locations, source, destination, reason). */
  | { type: "patchHeader"; patch: HeaderPatch }
  /** A new line at the end. */
  | { type: "addLine"; line: EditorLine }
  | { type: "removeLine"; lineId: string }
  /** A field of a line changed (the text as typed). `column` is a delivery's location id, or `quantity` / `newCount`. */
  | { type: "setCell"; lineId: string; column: string; text: string }
  /** A location was ticked: it joins the columns in the order of `order` (the location list); unknown ones stay behind. */
  | { type: "addLocation"; locationId: string; order: readonly string[] }
  /** A location was unticked: its column and its counts go. */
  | { type: "removeLocation"; locationId: string }
  /** The stock the server reported for the lines; the text the user typed stays. An empty map changes nothing. */
  | { type: "mergeAvailable"; available: ReadonlyMap<string, number | null> }
  /** A `stockChanged` refusal: the current stock of its lines, from which the corrections are recalculated. */
  | { type: "recalculate"; stock: ReadonlyMap<string, number> }
  /** The state again as a new value, so that a confirmed decimal is handed to autosave. */
  | { type: "release" };

/**
 * A typed field of a transfer or correction line. A correction keeps its two values in step: a typed new count gives the change
 * from the stock it is entered against, a typed change gives the new count.
 */
export function typeField(
  type: EditableMovementType,
  line: EditorLine,
  column: string,
  text: string,
): EditorLine {
  if (type === "transfer") return { ...line, quantity: text };
  const base = line.available ?? line.baseStock;
  if (column === "newCount") {
    const count = readCell(text, true);
    const change =
      count.kind === "value" && base !== null
        ? Math.round((count.value - base) * 1000) / 1000
        : null;
    return {
      ...line,
      newCount: text,
      quantity: change === null ? "" : signedText(change),
      enteredAs: "newCount",
      baseStock: base,
    };
  }
  const change = readCell(text, true);
  const newCount =
    change.kind === "value" && base !== null ? quantityText(base + change.value) : "";
  return { ...line, quantity: text, newCount, enteredAs: "change", baseStock: base };
}

export function movementEditorReducer(
  state: EditorState,
  action: MovementEditorAction,
): EditorState {
  switch (action.type) {
    case "patchHeader":
      return { ...state, ...action.patch };
    case "addLine":
      return { ...state, lines: [...state.lines, action.line] };
    case "removeLine":
      return { ...state, lines: state.lines.filter((line) => line.id !== action.lineId) };
    case "setCell":
      return {
        ...state,
        lines: state.lines.map((line) => {
          if (line.id !== action.lineId) return line;
          return state.type === "delivery"
            ? { ...line, counts: { ...line.counts, [action.column]: action.text } }
            : typeField(state.type, line, action.column, action.text);
        }),
      };
    case "addLocation": {
      // Columns follow the order of the location list.
      const chosen = new Set([...state.locationIds, action.locationId]);
      const ordered = action.order.filter((id) => chosen.has(id));
      const rest = state.locationIds.filter((id) => !ordered.includes(id));
      return { ...state, locationIds: [...ordered, ...rest] };
    }
    case "removeLocation":
      return {
        ...state,
        locationIds: state.locationIds.filter((id) => id !== action.locationId),
        lines: state.lines.map((line) => {
          const counts = { ...line.counts };
          delete counts[action.locationId];
          return { ...line, counts };
        }),
      };
    case "mergeAvailable":
      if (action.available.size === 0) return state;
      return {
        ...state,
        lines: state.lines.map((line) =>
          action.available.has(line.id)
            ? { ...line, available: action.available.get(line.id) ?? null }
            : line,
        ),
      };
    case "recalculate":
      return {
        ...state,
        lines: state.lines.map((line) => {
          const stock = action.stock.get(line.id);
          if (stock === undefined || line.article === null) return line;
          const current = { ...line, available: stock };
          return line.enteredAs === "newCount"
            ? typeField("correction", current, "newCount", line.newCount)
            : typeField("correction", current, "quantity", line.quantity);
        }),
      };
    case "release":
      return { ...state };
  }
}
