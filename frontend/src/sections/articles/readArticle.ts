import type { ApiClient } from "../../api/client";
import type { ArticleDetails } from "./types";

/** One article with the ETag that the next write sends as `If-Match`. */
export interface ArticleRead {
  article: ArticleDetails;
  etag: string;
}

/** Reads one article with its ETag. Rejects with NotFoundError on 404. */
export async function readArticle(api: ApiClient, id: string): Promise<ArticleRead> {
  const { data, etag } = await api.send<ArticleDetails>(
    "GET",
    `/api/articles/${encodeURIComponent(id)}`,
  );
  const article = data as ArticleDetails;
  return { article, etag: etag ?? article.etag };
}
