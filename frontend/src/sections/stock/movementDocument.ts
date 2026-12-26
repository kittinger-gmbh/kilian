import { parseDecimal } from "../../components/decimal";
import { t, type MessageKey } from "../../i18n/de";
import type {
  LineArticle,
  EditableMovementType,
  MovementReason,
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
  /** Correction: the location the line corrects (an id, `""` while none). */
  locationId: string;
  /** Transfer: the count. Correction: the change (signed text). */
  quantity: string;
  /** Correction: the new count (text). Derived from the change unless the user typed it. */
  newCount: string;
  /** Correction: how the line was entered (`change` or `newCount`); `null` until the user types. */
  enteredAs: string | null;
  /** Correction: the stock the line was entered against. */
  baseStock: number | null;
  /** Transfer: the stock at the source; correction: the stock at the line's location (from the lookup or the server). */
  available: number | null;
}

/** The whole editor state: the header of every type (unused fields stay empty) and the lines. */
export interface EditorState {
  type: EditableMovementType;
  /** Correction: the chosen reason. */
  reasonId: string;
  /** Delivery. */
  vendorId: string;
  locationIds: string[];
  /** Transfer. */
  sourceLocationId: string;
  destinationLocationId: string;
  /** Correction: the location the next line is added to (not part of the document). */
  correctionLocationId: string;
  lines: EditorLine[];
}

/** The header fields; the keys of `incomplete` problems and of the patches a header component reports. */
export type HeaderPatch = Partial<
  Pick<
    EditorState,
    | "reasonId"
    | "vendorId"
    | "locationIds"
    | "sourceLocationId"
    | "destinationLocationId"
    | "correctionLocationId"
  >
>;

export function emptyState(type: EditableMovementType): EditorState {
  return {
    type,
    reasonId: "",
    vendorId: "",
    locationIds: [],
    sourceLocationId: "",
    destinationLocationId: "",
    correctionLocationId: "",
    lines: [],
  };
}

/** 2.5 becomes "2,5": the text of a count field (no thousands separator, so it parses again). */
export function quantityText(value: number | string): string {
  return String(Number(value)).replace(".", ",");
}

/** A change as text with its sign and a plain minus: "+3", "-2" (parsed again by `readCell`). */
export function signedText(value: number): string {
  if (value === 0) return "0";
  return `${value < 0 ? "−" : "+"}${quantityText(Math.abs(value))}`;
}

/** The identity of a field, for the decimal confirmation and for focus: a delivery's location, or `quantity` / `newCount`. */
export function cellKey(lineId: string, column: string): string {
  return `${lineId}:${column}`;
}

export function newLine(
  article: EditorArticle,
  options: { available?: number | null; locationId?: string } = {},
): EditorLine {
  return {
    id: crypto.randomUUID(),
    article,
    articleName: article.name,
    counts: {},
    locationId: options.locationId ?? "",
    quantity: "",
    newCount: "",
    enteredAs: null,
    baseStock: null,
    available: options.available ?? null,
  };
}

/** The editor state of a stored movement. */
export function toEditorState(movement: StockMovement): EditorState {
  return {
    // A sale is finalized at once and never opened in the editor, so its type is one of the editable ones.
    type: movement.type as EditableMovementType,
    reasonId: movement.reason?.id ?? "",
    vendorId: movement.vendor?.id ?? "",
    locationIds: (movement.locations ?? []).map((location) => location.id),
    sourceLocationId: movement.sourceLocation?.id ?? "",
    destinationLocationId: movement.destinationLocation?.id ?? "",
    // The location the lines are at (a correction's location is locked while it has lines).
    correctionLocationId:
      movement.type === "correction"
        ? (movement.lines.find((line) => line.location != null)?.location?.id ?? "")
        : "",
    lines: movement.lines.map((line) => {
      const baseStock = line.baseStock == null ? null : Number(line.baseStock);
      const change = line.quantity == null ? null : Number(line.quantity);
      const correction = movement.type === "correction";
      return {
        id: line.id,
        article: line.article,
        articleName: line.articleName,
        counts: Object.fromEntries(
          (line.counts ?? []).map((count) => [count.locationId, quantityText(count.quantity)]),
        ),
        locationId: line.location?.id ?? "",
        quantity: change === null ? "" : correction ? signedText(change) : quantityText(change),
        newCount: baseStock !== null && change !== null ? quantityText(baseStock + change) : "",
        enteredAs: line.enteredAs ?? null,
        baseStock,
        available: line.available == null ? null : Number(line.available),
      };
    }),
  };
}

/** A typed quantity: its value, or the code of what is wrong with it. Empty text is no value and no error. */
export type CellValue =
  | { kind: "empty" }
  | { kind: "value"; value: number }
  | { kind: "invalid"; code: "invalidNumber" | "tooManyDecimals" | "outOfRange" };

/**
 * Reads a typed quantity. A correction's change and new count are signed (`signed`): a true minus (U+2212) or a plus is the sign;
 * the other fields take counts only.
 */
export function readCell(text: string, signed = false): CellValue {
  const trimmed = text.trim().replace("−", "-");
  if (trimmed === "") return { kind: "empty" };
  const negative = signed && trimmed.startsWith("-");
  const unsigned = signed ? trimmed.replace(/^[-+]/, "") : trimmed;
  const parsed = parseDecimal(unsigned);
  if (parsed === null) return { kind: "invalid", code: "invalidNumber" };
  if (parsed.decimals > 3) return { kind: "invalid", code: "tooManyDecimals" };
  if (parsed.value > MAX_QUANTITY) return { kind: "invalid", code: "outOfRange" };
  return { kind: "value", value: negative ? -parsed.value : parsed.value };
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

/**
 * What a line books, as the footer and the finalize summary count it: a delivery's counts, a transfer's count, a correction's
 * absolute change (the server's `totalQuantity`).
 */
function bookedQuantity(state: EditorState, line: EditorLine): number {
  switch (state.type) {
    case "delivery":
      return lineTotal(line, state.locationIds);
    case "transfer": {
      const cell = readCell(line.quantity);
      return cell.kind === "value" ? cell.value : 0;
    }
    case "correction": {
      const change = correctionChange(line);
      return change === null ? 0 : Math.abs(change);
    }
  }
}

/** The sum over all lines (the footer and the finalize summary). */
export function grandTotal(state: EditorState): number {
  const total = state.lines.reduce((sum, line) => sum + bookedQuantity(state, line), 0);
  return Math.round(total * 1000) / 1000;
}

/** How many counts are typed at `locationId` (asked before the location is removed). */
export function countsAt(state: EditorState, locationId: string): number {
  return state.lines.filter((line) => (line.counts[locationId] ?? "").trim() !== "").length;
}

/**
 * The change of a correction line: the entered change, or the new count minus the stock it was entered against. `null` while
 * nothing usable is typed.
 */
export function correctionChange(line: EditorLine): number | null {
  if (line.enteredAs === "newCount") {
    const count = readCell(line.newCount, true);
    if (count.kind !== "value" || line.baseStock === null) return null;
    return Math.round((count.value - line.baseStock) * 1000) / 1000;
  }
  const change = readCell(line.quantity, true);
  return change.kind === "value" ? change.value : null;
}

/** The new count of a correction line: the typed one, or the stock plus the change. `null` when unknown. */
export function correctionNewCount(line: EditorLine): number | null {
  if (line.enteredAs === "newCount") {
    const count = readCell(line.newCount, true);
    return count.kind === "value" ? count.value : null;
  }
  const change = readCell(line.quantity, true);
  const base = line.available ?? line.baseStock;
  if (change.kind !== "value" || base === null) return null;
  return Math.round((base + change.value) * 1000) / 1000;
}

/** The key of the field that holds what the user entered for a correction line (the one the decimal confirmation asks about). */
function enteredColumn(line: EditorLine): "newCount" | "quantity" {
  return line.enteredAs === "newCount" ? "newCount" : "quantity";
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
    let quantity: number | null = null;
    if (state.type === "transfer") {
      const cell = readCell(line.quantity);
      if (cell.kind === "value" && isConfirmed(cellKey(line.id, "quantity"), cell.value)) {
        quantity = cell.value;
      }
    } else if (state.type === "correction") {
      const change = correctionChange(line);
      const entered = readCell(line.enteredAs === "newCount" ? line.newCount : line.quantity, true);
      if (
        change !== null &&
        entered.kind === "value" &&
        isConfirmed(cellKey(line.id, enteredColumn(line)), entered.value)
      ) {
        quantity = change;
      }
    }
    const correction = state.type === "correction";
    return [
      {
        id: line.id,
        articleId: line.article.id,
        locationId: line.locationId === "" ? null : line.locationId,
        quantity,
        counts,
        enteredAs: correction ? line.enteredAs : null,
        baseStock: correction ? line.baseStock : null,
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
  | { code: "zeroQuantity" | "articleDeleted" | "articleInactive"; lineId: string }
  /** The line's article is commission goods, which change no stock (the server's `commissionArticle`); the line says the name. */
  | { code: "commissionArticle"; lineId: string }
  /** The line's article belongs to another vendor than the delivery's (the server's `vendorMismatch`); shown at the line. */
  | { code: "vendorMismatch"; lineId: string; vendorName: string }
  /** A transfer count above the stock at the source (`quantity`), or a correction whose new count is below zero (`newCount`). */
  | { code: "exceedsStock" | "belowZero"; lineId: string; locationId: string }
  /** The server refused a quantity below or at zero (`lines[i].quantity`, `notPositive`); shown at the line. */
  | { code: "notPositive"; lineId: string; locationId: string }
  /** The server refused the reason of a correction (`reasonId`, `notAllowed`). */
  | { code: "reasonNotAllowed" }
  /** A correction's change goes against the direction its reason allows (only `increase` or only `decrease`); shown at the entered field. */
  | {
      code: "directionNotAllowed";
      lineId: string;
      locationId: string;
      direction: "increase" | "decrease";
      reasonName: string;
    };

/**
 * Everything that keeps the movement from being finalized, in screen order (header, lines top to bottom, left to right). A
 * transfer or correction field is named by its column (`quantity`, `newCount`) in `locationId`. Stock shortages are not decided
 * here: the server refuses them at finalize (`insufficientStock`, `stockChanged`). The stock a line knows of (`available`) is
 * checked here: a transfer above it, a correction below zero. Without a known stock these checks are left to the server.
 */
export function validate(
  state: EditorState,
  isConfirmed: IsConfirmed,
  reasons: readonly Pick<MovementReason, "id" | "name" | "correctionDirection">[] = [],
): Problem[] {
  const problems: Problem[] = missingHeaderFields(state).map((field) => ({
    code: "incomplete",
    field,
  }));
  const reason =
    state.type === "correction" ? reasons.find((r) => r.id === state.reasonId) : undefined;
  if (state.lines.length === 0) {
    problems.push({ code: "noLines" });
    return problems;
  }
  for (const line of state.lines) {
    if (line.article === null) {
      problems.push({ code: "articleDeleted", lineId: line.id });
      continue;
    }
    if (!line.article.isActive) {
      // A deactivated article gets no new movement (C13); the server refuses it on finalize.
      problems.push({ code: "articleInactive", lineId: line.id });
    }
    if (state.type === "transfer") {
      problems.push(...fieldProblems(line, "quantity", line.quantity, isConfirmed));
      const cell = readCell(line.quantity);
      if (cell.kind !== "value" || cell.value <= 0) {
        problems.push({ code: "zeroQuantity", lineId: line.id });
      } else if (line.available !== null && cell.value > line.available) {
        problems.push({ code: "exceedsStock", lineId: line.id, locationId: "quantity" });
      }
      continue;
    }
    if (state.type === "correction") {
      const column = enteredColumn(line);
      problems.push(
        ...fieldProblems(
          line,
          column,
          column === "newCount" ? line.newCount : line.quantity,
          isConfirmed,
          true,
        ),
      );
      const change = correctionChange(line);
      if (change === null || change === 0) {
        problems.push({ code: "zeroQuantity", lineId: line.id });
      } else if (
        reason &&
        reason.correctionDirection !== "both" &&
        (reason.correctionDirection === "increase" ? change < 0 : change > 0)
      ) {
        problems.push({
          code: "directionNotAllowed",
          lineId: line.id,
          locationId: column,
          direction: reason.correctionDirection,
          reasonName: reason.name,
        });
      }
      const newCount = correctionNewCount(line);
      if (newCount !== null && newCount < 0 && line.available !== null) {
        problems.push({ code: "belowZero", lineId: line.id, locationId: "newCount" });
      }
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

/** The problems of one typed field: an invalid text, or a decimal that was not confirmed. */
function fieldProblems(
  line: EditorLine,
  column: string,
  text: string,
  isConfirmed: IsConfirmed,
  signed = false,
): Problem[] {
  const cell = readCell(text, signed);
  if (cell.kind === "invalid") return [{ code: cell.code, lineId: line.id, locationId: column }];
  if (cell.kind === "value" && !isConfirmed(cellKey(line.id, column), cell.value)) {
    return [{ code: "unconfirmed", lineId: line.id, locationId: column }];
  }
  return [];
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
    case "exceedsStock":
      return "stock.error.exceedsStock";
    case "belowZero":
      return "stock.error.belowZero";
    case "articleDeleted":
      return "stock.error.articleDeleted";
    case "articleInactive":
      return "stock.error.articleInactive";
    case "commissionArticle":
      // The line's own messages say it with the article's name (movementLineMessages.ts).
      return "stock.lookup.commission";
    case "vendorMismatch":
      return "stock.error.vendorMismatch";
    case "notPositive":
      return "stock.error.notPositive";
    case "reasonNotAllowed":
      return "stock.error.reasonNotAllowed";
    case "directionNotAllowed":
      return problem.direction === "increase"
        ? "stock.error.directionNotAllowed.increase"
        : "stock.error.directionNotAllowed.decrease";
  }
}

/** The German text of a problem with its placeholders filled in. */
export function problemText(problem: Problem): string {
  if (problem.code === "directionNotAllowed") {
    return t(problemMessage(problem), { name: problem.reasonName });
  }
  if (problem.code === "vendorMismatch") {
    return t(problemMessage(problem), { vendor: problem.vendorName });
  }
  return t(problemMessage(problem));
}

/** The lines a refused save or finalize named as having a deactivated article (`articleInactive`, `lineIds`). */
export function articleInactiveProblems(lineIds: readonly string[]): Problem[] {
  return lineIds.map((lineId) => ({ code: "articleInactive", lineId }));
}

/** The lines a refused save or finalize named as commission goods (`commissionArticle`, `lineIds`); they stay until the document changes. */
export function commissionArticleProblems(lineIds: readonly string[]): Problem[] {
  return lineIds.map((lineId) => ({ code: "commissionArticle", lineId }));
}

/** The lines a refused save or finalize named (`vendorMismatch`, `lineIds`) as problems; they stay until the document changes. */
export function vendorMismatchProblems(lineIds: readonly string[], vendorName: string): Problem[] {
  return lineIds.map((lineId) => ({ code: "vendorMismatch", lineId, vendorName }));
}

/**
 * The field errors of a refused save or finalize (ValidationProblem `errors`) that the editor shows at its fields.
 * `lines[i].quantity` = `notPositive` belongs to the line at index `i` of `lineIds`; other fields are left to the caller.
 */
export function problemsFromServer(
  errors: Record<string, readonly string[]>,
  lineIds: readonly string[],
): Problem[] {
  const problems: Problem[] = [];
  for (const [field, codes] of Object.entries(errors)) {
    if (field === "reasonId" && codes.includes("notAllowed")) {
      problems.push({ code: "reasonNotAllowed" });
      continue;
    }
    const match = /^lines\[(\d+)\]\.quantity$/.exec(field);
    const lineId = match ? lineIds[Number(match[1])] : undefined;
    if (lineId !== undefined && codes.includes("notPositive")) {
      problems.push({ code: "notPositive", lineId, locationId: "quantity" });
    }
  }
  return problems;
}
