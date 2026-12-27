import { t } from "../../i18n/de";
import { formatQuantity } from "../../lib/formatQuantity";
import {
  cellKey,
  correctionChange,
  correctionNewCount,
  problemMessage,
  problemText,
  readCell,
  type EditorLine,
  type EditorState,
  type Problem,
} from "./movementDocument";
import { lineValue } from "./movementLineColumns";

export interface LineMessage {
  tone: "hint" | "error";
  text: string;
}

/** What the lines show about the fields: the fields the user has left (`touched`) and the problems still open. */
export interface LineCheck {
  state: EditorState;
  locationName: (id: string) => string;
  problems: readonly Problem[];
  touched: ReadonlySet<string>;
}

/** The messages under a line: its own checks (typed text, stock) and the problems that name it, without repeats. */
export function lineMessages(
  { state, locationName, problems, touched }: LineCheck,
  line: EditorLine,
): LineMessage[] {
  const result: LineMessage[] = [];
  const seen = new Set<string>();
  const add = (text: string) => {
    if (!seen.has(text)) {
      seen.add(text);
      result.push({ tone: "error", text });
    }
  };
  if (line.article === null) add(t("stock.error.articleDeleted"));
  if (line.article !== null && !line.article.isActive) add(t("stock.error.articleInactive"));
  if (problems.some((p) => p.code === "commissionArticle" && p.lineId === line.id)) {
    add(t("stock.lookup.commission", { name: line.articleName }));
  }

  if (state.type === "delivery") {
    for (const locationId of state.locationIds) {
      const cell = readCell(line.counts[locationId] ?? "");
      if (cell.kind === "invalid" && touched.has(cellKey(line.id, locationId))) {
        add(
          `${locationName(locationId)}: ${t(problemMessage({ ...cell, lineId: line.id, locationId }))}`,
        );
      }
    }
  }

  if (state.type === "transfer") {
    const cell = readCell(line.quantity);
    if (cell.kind === "invalid" && touched.has(cellKey(line.id, "quantity"))) {
      add(t(problemMessage({ ...cell, lineId: line.id, locationId: "quantity" })));
    }
    if (cell.kind === "value" && line.available !== null && cell.value > line.available) {
      add(t("stock.lines.onlyAvailable", { n: formatQuantity(line.available) }));
    }
  }

  if (state.type === "correction") {
    for (const column of ["quantity", "newCount"] as const) {
      const cell = readCell(lineValue(state.type, line, column), true);
      if (cell.kind === "invalid" && touched.has(cellKey(line.id, column))) {
        add(t(problemMessage({ ...cell, lineId: line.id, locationId: column })));
      }
    }
    const change = correctionChange(line);
    const newCount = correctionNewCount(line);
    if (
      change === 0 &&
      (touched.has(cellKey(line.id, "quantity")) || touched.has(cellKey(line.id, "newCount")))
    ) {
      add(t("stock.lines.zeroChange"));
    }
    if (newCount !== null && newCount < 0 && line.available !== null) {
      add(t("stock.lines.belowZero", { n: formatQuantity(line.available) }));
    }
  }

  for (const problem of problems) {
    if (!("lineId" in problem) || problem.lineId !== line.id || problem.code === "articleDeleted")
      continue;
    // Said above with the article's name.
    if (problem.code === "commissionArticle") continue;
    // A correction's zero change is said by its own message above.
    if (state.type === "correction" && problem.code === "zeroQuantity") continue;
    // The stock checks are said by the line's own messages above (`onlyAvailable`, `belowZero`).
    if (problem.code === "exceedsStock" || problem.code === "belowZero") continue;
    const where =
      state.type === "delivery" && "locationId" in problem && problem.locationId
        ? `${locationName(problem.locationId)}: `
        : "";
    add(`${where}${problemText(problem)}`);
  }
  return result;
}

/** True for a field that is wrong and should say so. */
export function isFieldInvalid(
  { state, problems, touched }: LineCheck,
  line: EditorLine,
  column: string,
  first: boolean,
): boolean {
  const cell = readCell(lineValue(state.type, line, column), state.type === "correction");
  if (cell.kind === "invalid" && touched.has(cellKey(line.id, column))) return true;
  if (
    state.type === "transfer" &&
    cell.kind === "value" &&
    line.available !== null &&
    cell.value > line.available
  ) {
    return true;
  }
  if (state.type === "correction" && touched.has(cellKey(line.id, column))) {
    const change = correctionChange(line);
    const newCount = correctionNewCount(line);
    if (change === 0 || (newCount !== null && newCount < 0)) return true;
  }
  return problems.some(
    (p) =>
      "lineId" in p &&
      p.lineId === line.id &&
      (("locationId" in p && p.locationId === column) ||
        ((p.code === "zeroQuantity" || p.code === "vendorMismatch") && first)),
  );
}
