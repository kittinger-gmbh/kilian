import { useCallback, useState } from "react";
import { ApiError, NetworkError } from "../../api/client";
import { t } from "../../i18n/de";
import { CARD_PREFIX } from "../customers/cardNumber";
import { normalise, validate } from "../../lib/ean";
import type { CardLookupResult, LookupResult, PosArticle, TillCustomer } from "./types";

// Scan rule (research R9, FR-014–FR-016): only a valid EAN (spaces and hyphens removed) is looked up; anything else
// is text for the article search dialog.

export interface ScanOptions {
  /** `GET /api/articles/lookup` in auto mode; injected so the hook is testable without the network. */
  lookup: (input: string) => Promise<LookupResult>;
  /** A valid EAN with exactly one active article: the article is added by the page. */
  onAdd: (article: PosArticle) => void;
  /** Anything that is no valid EAN: the page opens the article search dialog prefilled with it. */
  onSearch: (q: string) => void;
  /** `POST /api/customers/card-lookup`: a valid card number of the customer range never goes to the article lookup. */
  lookupCard?: (cardNumber: string) => Promise<CardLookupResult>;
  /** The customer of a scanned card, to link on the sale. */
  onCustomer?: (customer: TillCustomer) => void;
  /** While true (a cash, null receipt or Kommissionsware dialog is open) a scan adds nothing and looks nothing up (feature 012). */
  paused?: boolean;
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
  const { lookup, onAdd, onSearch, lookupCard, onCustomer, paused = false } = options;
  const [message, setMessage] = useState<ScanMessage | null>(null);

  /** A valid card number of the customer range: links the customer, never adds an article (FR-022, FR-023). */
  const scanCard = useCallback(
    async (cardNumber: string): Promise<boolean> => {
      if (!lookupCard) {
        setMessage({
          text: t("pos.scan.unknownCard", { number: cardNumber }),
          advancedSearch: false,
        });
        return false;
      }
      let answer: CardLookupResult;
      try {
        answer = await lookupCard(cardNumber);
      } catch (error: unknown) {
        setMessage({ text: failureText(error), advancedSearch: false });
        return false;
      }
      if (answer.kind === "customer") {
        onCustomer?.(answer.customer);
      } else if (answer.kind === "unknown") {
        setMessage({
          text: t("pos.scan.unknownCard", { number: cardNumber }),
          advancedSearch: false,
        });
      } else {
        setMessage({
          text: t("pos.scan.customerInactive", { name: answer.displayName }),
          advancedSearch: false,
        });
      }
      return false;
    },
    [lookupCard, onCustomer],
  );

  const scan = useCallback(
    async (input: string): Promise<boolean> => {
      const text = input.trim();
      if (text === "" || paused) {
        return false;
      }
      if (validate(text) !== "valid") {
        setMessage(null);
        onSearch(text);
        return false;
      }
      const ean = normalise(text);
      setMessage(null);
      if (ean.startsWith(CARD_PREFIX)) {
        return scanCard(ean);
      }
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
    [lookup, onAdd, onSearch, scanCard, paused],
  );

  const clearMessage = useCallback(() => setMessage(null), []);

  return { scan, message, clearMessage };
}
