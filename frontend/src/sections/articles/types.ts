import type { components } from "../../api/schema";

// Aliases of the generated API types (src/api/schema.d.ts). ArticlePage and ArticleRefusal are not
// in the published openapi.json yet; add them here when the list (US3) needs them.

export type ArticleInput = components["schemas"]["ArticleInput"];
export type ChangeStamp = components["schemas"]["ChangeStamp"];
export type ArticleDetails = components["schemas"]["ArticleDetails"];
export type ArticleEan = components["schemas"]["ArticleEanResponse"];
