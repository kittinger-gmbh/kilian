import type { LookupResult, PosArticle } from "./types";

// STUB (T071, Haiku): the signature is final; the classification and the messages are implemented by T071.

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
  scan: (input: string) => Promise<void>;
  message: ScanMessage | null;
  clearMessage: () => void;
}

export function useScan(options: ScanOptions): UseScan {
  void options;
  return { scan: async () => {}, message: null, clearMessage: () => {} };
}
