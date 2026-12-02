import { useMemo } from "react";
import { createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type {
  CardPaymentAnswer,
  CardPayment,
  CardPaymentStart,
  CardTerminalSummary,
  DayClosing,
  DayClosingInput,
  LookupResult,
  Register,
  RegisterOverview,
  RegisterTransactionDetails,
  SaleInput,
} from "./types";

/** Typed calls of the point of sale; each returns the parsed body or throws the client's error classes. */
export interface PosApi {
  listRegisters(): Promise<Register[]>;
  getRegister(id: string): Promise<Register>;
  getOverview(
    registerId: string,
    query: { date?: string; page: number; group?: "receipts" | "cashMovements" },
  ): Promise<RegisterOverview>;
  getTransaction(registerId: string, transactionId: string): Promise<RegisterTransactionDetails>;
  lookup(input: string): Promise<LookupResult>;
  recordSale(registerId: string, sale: SaleInput): Promise<RegisterTransactionDetails>;
  /** The register's terminal for the payment step; null when none is assigned (feature 013). */
  getCardTerminal(registerId: string): Promise<CardTerminalSummary | null>;
  /** The active card payment, or the latest one that ended in the last 10 minutes; null (204) when there is none. */
  getCurrentCardPayment(registerId: string): Promise<CardPaymentAnswer | null>;
  /** Checks the sale, keeps it on the server and sends the amount to the terminal; refusals are a `ConflictError`. */
  startCardPayment(registerId: string, body: CardPaymentStart): Promise<CardPaymentAnswer>;
  /** Asks the terminal to abort the active payment; `etag` is the last answer's, sent as If-Match (202, 409, 412 are the answers). */
  abortCardPayment(registerId: string, etag: string): Promise<CardPaymentAnswer>;
  /** Resolves an unclear payment as failed (Admin, after 5 min); `etag` is sent as If-Match. */
  resolveCardPayment(
    registerId: string,
    cardPaymentId: string,
    etag: string,
  ): Promise<CardPaymentAnswer>;
  /** The name of an article, to show a basket restored from a stored sale. */
  getArticleName(articleId: string): Promise<string>;
  /** Closes the open day; refusals (`lastNumberChanged`, `noOpenDay`, `countMismatch`) are a `ConflictError`. */
  closeDay(registerId: string, input: DayClosingInput): Promise<DayClosing>;
}

/** The point-of-sale API client, built from the signed-in session like `useResourceApi`. */
export function usePosApi(): PosApi {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  return useMemo<PosApi>(
    () => ({
      listRegisters: () => api.getJson<Register[]>("/api/registers"),
      getRegister: (id) => api.getJson<Register>(`/api/registers/${encodeURIComponent(id)}`),
      getOverview: (registerId, query) => {
        const params = new URLSearchParams({ page: String(query.page) });
        if (query.date) params.set("date", query.date);
        if (query.group) params.set("group", query.group);
        return api.getJson<RegisterOverview>(
          `/api/pos/registers/${encodeURIComponent(registerId)}/overview?${params}`,
        );
      },
      getTransaction: (registerId, transactionId) =>
        api.getJson<RegisterTransactionDetails>(
          `/api/pos/registers/${encodeURIComponent(registerId)}/transactions/${encodeURIComponent(transactionId)}`,
        ),
      lookup: (input) =>
        api.getJson<LookupResult>(
          `/api/articles/lookup?${new URLSearchParams({ input, mode: "auto" })}`,
        ),
      recordSale: async (registerId, sale) => {
        const { data } = await api.send<RegisterTransactionDetails>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/sales`,
          { body: sale },
        );
        return data as RegisterTransactionDetails;
      },
      getCardTerminal: async (registerId) => {
        const answer = await api.getJson<{ terminal: CardTerminalSummary | null }>(
          `/api/pos/registers/${encodeURIComponent(registerId)}/card-terminal`,
        );
        return answer.terminal;
      },
      getCurrentCardPayment: async (registerId) => {
        const { data, etag } = await api.send<CardPayment>(
          "GET",
          `/api/pos/registers/${encodeURIComponent(registerId)}/card-payment`,
        );
        return data === undefined ? null : { payment: data, etag };
      },
      startCardPayment: async (registerId, body) => {
        const { data, etag } = await api.send<CardPayment>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/card-payment`,
          { body },
        );
        return { payment: data as CardPayment, etag };
      },
      abortCardPayment: async (registerId, etag) => {
        const { data, etag: answerEtag } = await api.send<CardPayment>(
          "DELETE",
          `/api/pos/registers/${encodeURIComponent(registerId)}/card-payment`,
          { etag },
        );
        return { payment: data as CardPayment, etag: answerEtag };
      },
      resolveCardPayment: async (registerId, cardPaymentId, etag) => {
        const { data, etag: answerEtag } = await api.send<CardPayment>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/card-payments/${encodeURIComponent(cardPaymentId)}/resolve`,
          { etag },
        );
        return { payment: data as CardPayment, etag: answerEtag };
      },
      getArticleName: async (articleId) =>
        (await api.getJson<{ name: string }>(`/api/articles/${encodeURIComponent(articleId)}`))
          .name,
      closeDay: async (registerId, input) => {
        const { data } = await api.send<DayClosing>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/closings`,
          { body: input },
        );
        return data as DayClosing;
      },
    }),
    [api],
  );
}
