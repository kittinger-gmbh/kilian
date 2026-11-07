import type { components } from "../../api/schema";

// Aliases of the generated API types (src/api/schema.d.ts). The valuation ("Bewertung", feature 006) is added here
// until the generated types carry it.

export type ArticleInput = components["schemas"]["ArticleInput"] & {
  /** The stored valuation; `null` removes it (feature 006). */
  valuation?: number | null;
};
export type ChangeStamp = components["schemas"]["ChangeStamp"];
export type ArticleDetails = components["schemas"]["ArticleDetails"] & {
  /** The stored valuation, `null` when none (feature 006). */
  valuation?: number | string | null;
};
export type ArticleEan = components["schemas"]["ArticleEan"];

// The generated schemas type 32-bit and double numbers as `number | string`; the API sends numbers, so the list types narrow them.
type GeneratedArticle = components["schemas"]["Article"];
type GeneratedArticlePage = components["schemas"]["ArticlePage"];

export type Article = Omit<
  GeneratedArticle,
  "buyingPrice" | "sellingPrice" | "stockTotal" | "stockAtLocation"
> & {
  buyingPrice: number;
  sellingPrice: number;
  /** The stock over all locations (feature 005). */
  stockTotal: number;
  /** The stock at the location of `stockLocationId`; only in searches with a location. */
  stockAtLocation?: number;
};

export type ArticlePage = Omit<
  GeneratedArticlePage,
  "items" | "page" | "pageSize" | "pageCount" | "matchCount" | "totalCount"
> & {
  items: Article[];
  page: number;
  pageSize: number;
  pageCount: number;
  matchCount: number;
  totalCount: number;
};
