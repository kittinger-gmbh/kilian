import { readSort, writeSort, type SortState } from "../../components/sortState";
import { text, uuid } from "../articles/articleQuery";
import type { ValueBasis } from "./types";

/** The columns of the evaluation that can be sorted (the columns with a filter, feature 008). */
export const EVALUATION_SORT_KEYS = [
  "article",
  "vendor",
  "value",
  "stock",
  "counted",
  "difference",
] as const;
export type EvaluationSortKey = (typeof EVALUATION_SORT_KEYS)[number];

/** The display of the evaluation: "Alle anzeigen", "Nur Differenzen anzeigen", "Nur Fehlende anzeigen". */
export type EvaluationView = "all" | "differences" | "missing";

/**
 * The criteria of the evaluation page, kept in the address (ui-routes "Evaluation page"). Unknown or invalid
 * values are dropped when the address is read; the page starts at 1.
 */
export interface EvaluationCriteria {
  view: EvaluationView;
  /** Contained in the article name or manufacturer number. */
  article?: string;
  vendorId?: string;
  /** The "Wert" select: the stored valuation or EK netto; absent = all. */
  valueBasis?: ValueBasis;
  stockFrom?: number;
  stockTo?: number;
  countedFrom?: number;
  countedTo?: number;
  differenceFrom?: number;
  differenceTo?: number;
  /** The sorted column and direction; absent = vendor, then article name. */
  sort?: SortState<EvaluationSortKey>;
  page: number;
}

/** Stock quantities: signed (differences and negative stock), at most three decimals, written with a point. */
const QUANTITY_PATTERN = /^-?\d{1,9}(?:\.\d{1,3})?$/;

const VIEWS: readonly EvaluationView[] = ["all", "differences", "missing"];

function quantity(value: string | null): number | undefined {
  return value && QUANTITY_PATTERN.test(value) ? Number(value) : undefined;
}

function viewOf(value: string | null): EvaluationView {
  return VIEWS.find((view) => view === value) ?? "all";
}

function valueBasisOf(value: string | null): ValueBasis | undefined {
  return value === "valuation" || value === "buyingPrice" ? value : undefined;
}

/** A from/to pair; a reversed range is swapped, so the filter still works. */
function range(
  params: URLSearchParams,
  fromKey: string,
  toKey: string,
): [number | undefined, number | undefined] {
  const from = quantity(params.get(fromKey));
  const to = quantity(params.get(toKey));
  if (from !== undefined && to !== undefined && from > to) {
    return [to, from];
  }
  return [from, to];
}

/** Reads the criteria from the address. */
export function parseEvaluationCriteria(params: URLSearchParams): EvaluationCriteria {
  const page = Number(params.get("page"));
  const [stockFrom, stockTo] = range(params, "stockFrom", "stockTo");
  const [countedFrom, countedTo] = range(params, "countedFrom", "countedTo");
  const [differenceFrom, differenceTo] = range(params, "differenceFrom", "differenceTo");
  return {
    view: viewOf(params.get("view")),
    article: text(params, "article"),
    vendorId: uuid(params, "vendorId"),
    valueBasis: valueBasisOf(params.get("valueBasis")),
    stockFrom,
    stockTo,
    countedFrom,
    countedTo,
    differenceFrom,
    differenceTo,
    sort: readSort(params, EVALUATION_SORT_KEYS),
    page: Number.isInteger(page) && page >= 1 ? page : 1,
  };
}

/** Writes the criteria to the address; the default view, empty criteria and the first page are left out. */
export function toSearchParams(criteria: EvaluationCriteria): URLSearchParams {
  const params = new URLSearchParams();
  const entries: [string, string | number | undefined][] = [
    ["view", criteria.view === "all" ? undefined : criteria.view],
    ["article", criteria.article],
    ["vendorId", criteria.vendorId],
    ["valueBasis", criteria.valueBasis],
    ["stockFrom", criteria.stockFrom],
    ["stockTo", criteria.stockTo],
    ["countedFrom", criteria.countedFrom],
    ["countedTo", criteria.countedTo],
    ["differenceFrom", criteria.differenceFrom],
    ["differenceTo", criteria.differenceTo],
    ["page", criteria.page > 1 ? criteria.page : undefined],
  ];
  for (const [key, value] of entries) {
    if (value !== undefined && value !== "") {
      params.set(key, String(value));
    }
  }
  writeSort(params, criteria.sort);
  return params;
}

/** The query of `GET /api/inventory-runs/{id}/evaluation`: the view and the page are always sent. */
export function toApiParams(criteria: EvaluationCriteria): URLSearchParams {
  const params = toSearchParams(criteria);
  params.set("view", criteria.view);
  params.set("page", String(criteria.page));
  return params;
}

/** A change of criteria starts again on the first page. */
export function changeCriteria(
  current: EvaluationCriteria,
  change: Partial<Omit<EvaluationCriteria, "page">>,
): EvaluationCriteria {
  return { ...current, ...change, page: 1 };
}

/** "Filter zurücksetzen": every filter goes, the view ("Anzeige") and the sort stay. */
export function resetFilters(current: EvaluationCriteria): EvaluationCriteria {
  return { view: current.view, sort: current.sort, page: 1 };
}
