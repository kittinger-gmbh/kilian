import { parseDecimal } from "../../components/decimal";
import type { MessageKey } from "../../i18n/de";
import type {
  LineArticle,
  MovementType,
  StockMovement,
  StockMovementDocument,
  StockMovementDocumentLine,
} from "./types";

/** The highest quantity the server accepts (data-model.md, `Quantity`). */
export const MAX_QUANTITY = 99999.999;

/** The article of a line; `null` on a line whose article was deleted in the meantime. */
export type EditorArticle = LineArticle;

/** One line as the editor holds it. Quantities stay text while they are typed. */
export interface EditorLine {
  /** Created by the client (`crypto.randomUUID()`) and unchanged across saves. */
  id: string;
  article: EditorArticle | null;
  articleName: string;
  /** Delivery: the typed count per location id. */
  counts: Record<string, string>;
  /** Transfer and correction (US5, US6): the line's location, its quantity or change, and how a correction was entered. */
  locationId: string;
  quantity: string;
  enteredAs: string | null;
  baseStock: number | null;
}

/** The whole editor state: the header of every type (unused fields stay empty) and the lines. */
export interface EditorState {
  type: MovementType;
  /** Correction: the chosen reason. */
  reasonId: string;
  /** Delivery. */
  vendorId: string;
  locationIds: string[];
  /** Transfer. */
  sourceLocationId: string;
  destinationLocationId: string;
  lines: EditorLine[];
}

/** The header fields; the keys of `incomplete` problems and of the patches a header component reports. */
export type HeaderPatch = Partial<
  Pick<
    EditorState,
    "reasonId" | "vendorId" | "locationIds" | "sourceLocationId" | "destinationLocationId"
  >
>;

export function emptyState(type: MovementType): EditorState {
  return {
    type,
    reasonId: "",
    vendorId: "",
    locationIds: [],
    sourceLocationId: "",
    destinationLocationId: "",
    lines: [],
  };
}

/** 2.5 becomes "2,5": the text of a count field (no thousands separator, so it parses again). */
export function quantityText(value: number | string): string {
  return String(Number(value)).replace(".", ",");
}

/** The identity of a count field, for the decimal confirmation and for focus. */
export function cellKey(lineId: string, locationId: string): string {
  return `${lineId}:${locationId}`;
}

export function newLine(article: EditorArticle): EditorLine {
  return {
    id: crypto.randomUUID(),
    article,
    articleName: article.name,
    counts: {},
    locationId: "",
    quantity: "",
    enteredAs: null,
    baseStock: null,
  };
}

/** The editor state of a stored movement. */
export function toEditorState(movement: StockMovement): EditorState {
  return {
    type: movement.type,
    reasonId: movement.reason?.id ?? "",
    vendorId: movement.vendor?.id ?? "",
    locationIds: (movement.locations ?? []).map((location) => location.id),
    sourceLocationId: movement.sourceLocation?.id ?? "",
    destinationLocationId: movement.destinationLocation?.id ?? "",
    lines: movement.lines.map((line) => ({
      id: line.id,
      article: line.article,
      articleName: line.articleName,
      counts: Object.fromEntries(
        (line.counts ?? []).map((count) => [count.locationId, quantityText(count.quantity)]),
      ),
      locationId: line.location?.id ?? "",
      quantity: line.quantity === undefined ? "" : quantityText(line.quantity),
      enteredAs: line.enteredAs ?? null,
      baseStock: line.baseStock === undefined ? null : Number(line.baseStock),
    })),
  };
}

/** A typed quantity: its value, or the code of what is wrong with it. Empty text is no value and no error. */
export type CellValue =
  | { kind: "empty" }
  | { kind: "value"; value: number }
  | { kind: "invalid"; code: "invalidNumber" | "tooManyDecimals" | "outOfRange" };

export function readCell(text: string): CellValue {
  if (text.trim() === "") return { kind: "empty" };
  const parsed = parseDecimal(text);
  if (parsed === null) return { kind: "invalid", code: "invalidNumber" };
  if (parsed.decimals > 3) return { kind: "invalid", code: "tooManyDecimals" };
  if (parsed.value > MAX_QUANTITY) return { kind: "invalid", code: "outOfRange" };
  return { kind: "value", value: parsed.value };
}

/** Whether a value may go to autosave: whole numbers and decimals the user confirmed (research R4, R9). */
export type IsConfirmed = (key: string, value: number) => boolean;

/** The sum of a delivery line's valid counts at the chosen locations. */
export function lineTotal(line: EditorLine, locationIds: readonly string[]): number {
  let total = 0;
  for (const locationId of locationIds) {
    const cell = readCell(line.counts[locationId] ?? "");
    if (cell.kind === "value") total += cell.value;
  }
  return Math.round(total * 1000) / 1000;
}

/** The sum over all lines (the footer and the finalize summary). */
export function grandTotal(state: EditorState): number {
  const total = state.lines.reduce((sum, line) => sum + lineTotal(line, state.locationIds), 0);
  return Math.round(total * 1000) / 1000;
}

/** How many counts are typed at `locationId` (asked before the location is removed). */
export function countsAt(state: EditorState, locationId: string): number {
  return state.lines.filter((line) => (line.counts[locationId] ?? "").trim() !== "").length;
}

/**
 * The save body (`PUT`, and the content of the creating `POST`). Counts that are empty, invalid or decimals still waiting for
 * their confirmation are left out, so every stored value is a valid, confirmed one. Lines without an article cannot be sent.
 */
export function toDocument(state: EditorState, isConfirmed: IsConfirmed): StockMovementDocument {
  const lines = state.lines.flatMap((line): StockMovementDocumentLine[] => {
    if (line.article === null) return [];
    const counts =
      state.type === "delivery"
        ? state.locationIds.flatMap((locationId) => {
            const cell = readCell(line.counts[locationId] ?? "");
            return cell.kind === "value" && isConfirmed(cellKey(line.id, locationId), cell.value)
              ? [{ locationId, quantity: cell.value }]
              : [];
          })
        : null;
    const quantity = readCell(line.quantity);
    return [
      {
        id: line.id,
        articleId: line.article.id,
        locationId: line.locationId === "" ? null : line.locationId,
        quantity:
          state.type !== "delivery" &&
          quantity.kind === "value" &&
          isConfirmed(cellKey(line.id, line.locationId), quantity.value)
            ? quantity.value
            : null,
        counts,
        enteredAs: line.enteredAs,
        baseStock: line.baseStock,
      },
    ];
  });
  switch (state.type) {
    case "delivery":
      return {
        vendorId: state.vendorId === "" ? null : state.vendorId,
        locationIds: state.locationIds,
        lines,
      };
    case "transfer":
      return {
        sourceLocationId: state.sourceLocationId === "" ? null : state.sourceLocationId,
        destinationLocationId:
          state.destinationLocationId === "" ? null : state.destinationLocationId,
        lines,
      };
    case "correction":
      return { reasonId: state.reasonId === "" ? null : state.reasonId, lines };
  }
}

/** The header fields a type still lacks, in the order the editor shows them (the server's `incomplete.fields`). */
export type HeaderField = "vendor" | "locations" | "source" | "destination" | "reason";

export function missingHeaderFields(state: EditorState): HeaderField[] {
  switch (state.type) {
    case "delivery":
      return [
        ...(state.vendorId === "" ? (["vendor"] as const) : []),
        ...(state.locationIds.length === 0 ? (["locations"] as const) : []),
      ];
    case "transfer":
      return [
        ...(state.sourceLocationId === "" ? (["source"] as const) : []),
        ...(state.destinationLocationId === "" ? (["destination"] as const) : []),
      ];
    case "correction":
      return state.reasonId === "" ? ["reason"] : [];
  }
}

/** Something that blocks finalizing; the codes follow the server's (`incomplete`, `noLines`, `zeroQuantity`, …). */
export type Problem =
  | { code: "incomplete"; field: HeaderField }
  | { code: "noLines" }
  | { code: "invalidNumber" | "tooManyDecimals" | "outOfRange"; lineId: string; locationId: string }
  /** A decimal count that was not confirmed yet, so it is not part of the draft. */
  | { code: "unconfirmed"; lineId: string; locationId: string }
  | { code: "zeroQuantity" | "articleDeleted"; lineId: string };

/**
 * Everything that keeps the movement from being finalized, in screen order (header, lines top to bottom, left to right).
 * Delivery only so far; transfer and correction add their line rules to the `switch`.
 */
export function validate(state: EditorState, isConfirmed: IsConfirmed): Problem[] {
  const problems: Problem[] = missingHeaderFields(state).map((field) => ({
    code: "incomplete",
    field,
  }));
  if (state.lines.length === 0) {
    problems.push({ code: "noLines" });
    return problems;
  }
  for (const line of state.lines) {
    if (line.article === null) {
      problems.push({ code: "articleDeleted", lineId: line.id });
      continue;
    }
    if (state.type !== "delivery") continue;
    let cellProblem = false;
    for (const locationId of state.locationIds) {
      const cell = readCell(line.counts[locationId] ?? "");
      if (cell.kind === "invalid") {
        cellProblem = true;
        problems.push({ code: cell.code, lineId: line.id, locationId });
      } else if (cell.kind === "value" && !isConfirmed(cellKey(line.id, locationId), cell.value)) {
        cellProblem = true;
        problems.push({ code: "unconfirmed", lineId: line.id, locationId });
      }
    }
    if (!cellProblem && lineTotal(line, state.locationIds) <= 0) {
      problems.push({ code: "zeroQuantity", lineId: line.id });
    }
  }
  return problems;
}

const HEADER_MESSAGES: Record<HeaderField, MessageKey> = {
  vendor: "stock.error.incomplete.vendor",
  locations: "stock.error.incomplete.locations",
  source: "stock.error.incomplete.source",
  destination: "stock.error.incomplete.destination",
  reason: "stock.error.incomplete.reason",
};

/** The German message of a problem (keys in `de.ts`). */
export function problemMessage(problem: Problem): MessageKey {
  switch (problem.code) {
    case "incomplete":
      return HEADER_MESSAGES[problem.field];
    case "noLines":
      return "stock.error.noLines";
    case "invalidNumber":
      return "stock.error.invalidNumber";
    case "tooManyDecimals":
      return "stock.error.tooManyDecimals";
    case "outOfRange":
      return "stock.error.outOfRange";
    case "unconfirmed":
      return "stock.error.unconfirmed";
    case "zeroQuantity":
      return "stock.error.zeroQuantity";
    case "articleDeleted":
      return "stock.error.articleDeleted";
  }
}
