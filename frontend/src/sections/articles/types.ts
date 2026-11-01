import type { components } from "../../api/schema";

// Aliases of the generated API types (src/api/schema.d.ts).

export type ArticleInput = components["schemas"]["ArticleInput"];
export type ChangeStamp = components["schemas"]["ChangeStamp"];
export type ArticleDetails = components["schemas"]["ArticleDetails"];
export type ArticleEan = components["schemas"]["ArticleEan"];

// The generated schemas type 32-bit and double numbers as `number | string`; the API sends numbers, so the list types narrow them.
type GeneratedArticle = components["schemas"]["Article"];
type GeneratedArticlePage = components["schemas"]["ArticlePage"];

export type Article = Omit<
  GeneratedArticle,
  "articleNumber" | "buyingPrice" | "sellingPrice" | "stockTotal" | "stockAtLocation"
> & {
  articleNumber: number;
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
