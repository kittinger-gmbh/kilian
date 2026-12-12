import { ConflictError, NetworkError, type ApiClient } from "../../api/client";
import type { InventoryArticle, InventoryEntry } from "./types";

/**
 * The manual mode's dialog: none, the count of a found article, the no-match dialog, the advanced search, the count of
 * an existing entry (edit, with the article read by id) or the confirmation of its deletion.
 */
export type Manual =
  | { step: "idle" }
  | { step: "count"; article: InventoryArticle }
  | { step: "noMatch"; kind: "ean" | "text"; input: string }
  | { step: "search"; initial: { name?: string; ean?: string } }
  | { step: "edit"; article: InventoryArticle; entry: InventoryEntry }
  | { step: "delete"; entry: InventoryEntry };

export type Lookup =
  | { kind: "found"; article: InventoryArticle }
  | { kind: "miss"; code: "noArticle" | "invalidEan"; ean?: string }
  | { kind: "failed"; network: boolean };

/** `GET …/lookup` with one of `ean` or `articleId`; a 422 miss is an answer, not a failure. */
export async function lookupArticle(api: ApiClient, runId: string, query: string): Promise<Lookup> {
  try {
    const article = await api.getJson<InventoryArticle>(
      `/api/inventory-runs/${encodeURIComponent(runId)}/lookup?${query}`,
    );
    return { kind: "found", article };
  } catch (error) {
    if (
      error instanceof ConflictError &&
      (error.code === "noArticle" || error.code === "invalidEan")
    ) {
      return { kind: "miss", code: error.code, ean: error.ean };
    }
    return { kind: "failed", network: error instanceof NetworkError };
  }
}
