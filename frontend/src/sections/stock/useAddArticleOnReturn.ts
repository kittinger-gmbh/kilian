import { useEffect, useRef } from "react";
import { useSearchParams } from "react-router";
import type { ApiClient } from "../../api/client";
import type { StatusMessage } from "../../components/StatusBar";
import { t } from "../../i18n/de";
import type { EditorArticle } from "./movementDocument";

/** Back from the article form: `?addArticle={id}` adds the new article and focuses its count (research R10). */
export function useAddArticleOnReturn(
  api: ApiClient,
  addArticle: (article: EditorArticle) => void,
  setMessage: (message: StatusMessage | null) => void,
) {
  const [searchParams, setSearchParams] = useSearchParams();
  const addId = searchParams.get("addArticle");
  const handledAdd = useRef<string | null>(null);
  useEffect(() => {
    if (addId === null || handledAdd.current === addId) return;
    handledAdd.current = addId;
    api
      .getJson<{
        id: string;
        name: string;
        isActive: boolean;
        eans: { ean: string; isMain: boolean }[];
      }>(`/api/articles/${encodeURIComponent(addId)}`)
      .then(
        (article) => {
          addArticle({
            id: article.id,
            name: article.name,
            isActive: article.isActive,
            mainEan: article.eans.find((e) => e.isMain)?.ean ?? null,
          });
          setMessage({ tone: "success", text: t("stock.articleCreated", { name: article.name }) });
        },
        () => setMessage({ tone: "error", text: t("common.saveFailed") }),
      );
    setSearchParams(
      (previous) => {
        const next = new URLSearchParams(previous);
        next.delete("addArticle");
        return next;
      },
      { replace: true },
    );
  }, [addId, api, addArticle, setMessage, setSearchParams]);
}
