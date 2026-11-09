import { readSort, writeSort, type SortState } from "../../components/sortState";

/** The columns of the article list that can be sorted (the columns with a filter, feature 008). */
export const ARTICLE_SORT_KEYS = ["name", "vendor", "category", "sellingPrice", "stock"] as const;
export type ArticleSortKey = (typeof ARTICLE_SORT_KEYS)[number];

/**
 * The criteria of the article list, kept in the address (research R4, ui-routes "Routes"). Unknown
 * or invalid values are dropped when the address is read; the page starts at 1.
 */
export interface ArticleCriteria {
  q?: string;
  name?: string;
  vendorId?: string;
  categoryId?: string;
  sellingPriceFrom?: number;
  sellingPriceTo?: number;
  /** The quick filter "Bestand": total stock above 0 (`inStock`), 0 (`noStock`) or below 0 (`negative`); absent = all. */
  stock?: "inStock" | "noStock" | "negative";
  /** The switch "Deaktivierte anzeigen". */
  inactive?: boolean;
  /** The sorted column and direction; absent = the default order (name). */
  sort?: SortState<ArticleSortKey>;
  page: number;
}

const UUID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const PRICE_PATTERN = /^\d{1,5}(?:\.\d{1,2})?$/;
const TEXT_MAX_LENGTH = 200;

export function text(params: URLSearchParams, key: string): string | undefined {
  const value = params.get(key)?.trim();
  return value && value.length <= TEXT_MAX_LENGTH ? value : undefined;
}

export function uuid(params: URLSearchParams, key: string): string | undefined {
  const value = params.get(key);
  return value && UUID_PATTERN.test(value) ? value : undefined;
}

export function price(value: string | null): number | undefined {
  return value && PRICE_PATTERN.test(value) ? Number(value) : undefined;
}

/** The stock criterion of the address; anything else means all articles. */
export function stockOf(value: string | null): "inStock" | "noStock" | "negative" | undefined {
  return value === "inStock" || value === "noStock" || value === "negative" ? value : undefined;
}

/** Reads the criteria from the address. A reversed price range is swapped, so the filter still works. */
export function parseCriteria(params: URLSearchParams): ArticleCriteria {
  const page = Number(params.get("page"));
  let sellingPriceFrom = price(params.get("sellingPriceFrom"));
  let sellingPriceTo = price(params.get("sellingPriceTo"));
  if (
    sellingPriceFrom !== undefined &&
    sellingPriceTo !== undefined &&
    sellingPriceFrom > sellingPriceTo
  ) {
    [sellingPriceFrom, sellingPriceTo] = [sellingPriceTo, sellingPriceFrom];
  }
  return {
    q: text(params, "q"),
    name: text(params, "name"),
    vendorId: uuid(params, "vendorId"),
    categoryId: uuid(params, "categoryId"),
    sellingPriceFrom,
    sellingPriceTo,
    stock: stockOf(params.get("stock")),
    inactive: params.get("inactive") === "1" ? true : undefined,
    sort: readSort(params, ARTICLE_SORT_KEYS),
    page: Number.isInteger(page) && page >= 1 ? page : 1,
  };
}

/** Writes the criteria to the address; empty criteria and the first page are left out. */
export function toSearchParams(criteria: ArticleCriteria): URLSearchParams {
  const params = new URLSearchParams();
  const entries: [string, string | number | undefined][] = [
    ["q", criteria.q],
    ["name", criteria.name],
    ["vendorId", criteria.vendorId],
    ["categoryId", criteria.categoryId],
    ["sellingPriceFrom", criteria.sellingPriceFrom],
    ["sellingPriceTo", criteria.sellingPriceTo],
    ["stock", criteria.stock],
    ["inactive", criteria.inactive ? "1" : undefined],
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

/** The query of `GET /api/articles` for the list: the switch chooses between active and all articles. */
export function toApiParams(criteria: ArticleCriteria): URLSearchParams {
  const params = toSearchParams({ ...criteria, inactive: undefined });
  params.set("status", criteria.inactive ? "all" : "active");
  params.set("page", String(criteria.page));
  return params;
}

/** A change of criteria starts again on the first page. */
export function changeCriteria(
  current: ArticleCriteria,
  change: Partial<Omit<ArticleCriteria, "page">>,
): ArticleCriteria {
  return { ...current, ...change, page: 1 };
}
