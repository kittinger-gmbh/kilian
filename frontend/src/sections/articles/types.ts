import type { components } from "../../api/schema";

// Aliases of the generated API types (src/api/schema.d.ts).

export type ArticleInput = components["schemas"]["ArticleInput"];
export type ChangeStamp = components["schemas"]["ChangeStamp"];
export type ArticleDetails = components["schemas"]["ArticleDetails"];
export type ArticleEan = components["schemas"]["ArticleEan"];

// Article and ArticlePage until the backend publishes them (contracts/openapi.yaml).
export interface Article {
  id: string;
  articleNumber: number;
  name: string;
  vendor: components["schemas"]["VendorRef"];
  category: components["schemas"]["CategoryRef"];
  buyingPrice: number;
  sellingPrice: number;
  isActive: boolean;
  etag: string;
}

export interface ArticlePage {
  items: Article[];
  page: number;
  pageSize: number;
  pageCount: number;
  matchCount: number;
  totalCount: number;
}
