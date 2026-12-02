import { useCallback, useState } from "react";
import { ApiError, NetworkError } from "../../api/client";
import { t } from "../../i18n/de";
import { normalise, validate } from "../articles/ean";
import type { LookupResult, PosArticle } from "./types";

// Scan rule (research R9, FR-014–FR-016): only a valid EAN (spaces and hyphens removed) is looked up; anything else
// is text for the article search dialog.

export interface ScanOptions {
  /** `GET /api/articles/lookup` in auto mode; injected so the hook is testable without the network. */
  lookup: (input: string) => Promise<LookupResult>;
  /** A valid EAN with exactly one active article: the article is added by the page. */
  onAdd: (article: PosArticle) => void;
  /** Anything that is no valid EAN: the page opens the article search dialog prefilled with it. */
  onSearch: (q: string) => void;
}

/** A message for the status bar; `advancedSearch` adds the "Erweiterte Suche" action. */
export interface ScanMessage {
  text: string;
  advancedSearch: boolean;
}

export interface UseScan {
  /** Resolves `true` when an article was added to the basket (the camera frame turns green), else `false`. */
  scan: (input: string) => Promise<boolean>;
  message: ScanMessage | null;
  clearMessage: () => void;
}

/** The status-bar text of a failed lookup: a network problem, or an unexpected answer with its trace id. */
function failureText(error: unknown): string {
  if (error instanceof NetworkError) {
    return t("error.network.body");
  }
  return t("error.unexpected.body", {
    traceId: error instanceof ApiError ? (error.traceId ?? "-") : "-",
  });
}

export function useScan(options: ScanOptions): UseScan {
  const { lookup, onAdd, onSearch } = options;
  const [message, setMessage] = useState<ScanMessage | null>(null);

  const scan = useCallback(
    async (input: string): Promise<boolean> => {
      const text = input.trim();
      if (text === "") {
        return false;
      }
      if (validate(text) !== "valid") {
        setMessage(null);
        onSearch(text);
        return false;
      }
      const ean = normalise(text);
      setMessage(null);
      let answer: LookupResult;
      try {
        answer = await lookup(ean);
      } catch (error: unknown) {
        setMessage({ text: failureText(error), advancedSearch: false });
        return false;
      }
      const article = answer.match;
      if (!article) {
        setMessage({ text: t("pos.scan.notFound", { ean }), advancedSearch: true });
        return false;
      }
      if (!article.isActive) {
        setMessage({
          text: t("pos.scan.deactivated", { name: article.name }),
          advancedSearch: false,
        });
        return false;
      }
      onAdd(article);
      return true;
    },
    [lookup, onAdd, onSearch],
  );

  const clearMessage = useCallback(() => setMessage(null), []);

  return { scan, message, clearMessage };
}
