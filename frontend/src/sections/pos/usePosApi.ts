import { useMemo } from "react";
import { ConflictError, createApiClient, NotFoundError } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type {
  CardPaymentAnswer,
  CardPayment,
  CardLookupResult,
  CardPaymentStart,
  CardTerminalSummary,
  CommissionGroup,
  DayClosing,
  DayClosingInput,
  LookupResult,
  PrintOutcome,
  Register,
  RegisterOverview,
  ReceiptPrintResult,
  RegisterTransactionDetails,
  SaleInput,
  TillCustomer,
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
  /** The subcategories and articles of the "Kommissionsware" dialog (feature 017). */
  getCommissionArticles(): Promise<CommissionGroup[]>;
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
  /** The display name of a customer (`GET /api/customers/{id}`), for a restored card payment's basket. */
  getCustomerName(customerId: string): Promise<string>;
  /** The customer of a scanned card (`POST /api/customers/card-lookup`): 404 unknownCard and 409 customerInactive are answers, not errors. */
  lookupCustomerCard(cardNumber: string): Promise<CardLookupResult>;
  /** Till search over active customers (`POST /api/customers/search`, at most 20). */
  searchCustomers(term: string): Promise<TillCustomer[]>;
  /** The state of one receipt print (the automatic one of a sale, or one started with `printReceipt`). */
  getReceiptPrint(registerId: string, printId: string): Promise<ReceiptPrintResult>;
  /** "Beleg drucken": prints the receipt of a transaction; `printId` is client-generated (idempotency). */
  printReceipt(
    registerId: string,
    transactionId: string,
    printId: string,
  ): Promise<ReceiptPrintResult>;
  /** The receipt as a PNG (576 px wide). */
  getReceiptImage(registerId: string, transactionId: string): Promise<Blob>;
  /** Closes the open day; refusals (`lastNumberChanged`, `noOpenDay`, `countMismatch`) are a `ConflictError`. */
  closeDay(registerId: string, input: DayClosingInput): Promise<DayClosing>;
  /** "Tagesbericht drucken": prints the report of a closed day (`date` as `yyyy-MM-dd`) and waits for the outcome. */
  printDayReport(registerId: string, date: string): Promise<PrintOutcome>;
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
      getCommissionArticles: () => api.getJson<CommissionGroup[]>("/api/pos/commission-articles"),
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
      getCustomerName: async (customerId) =>
        (
          await api.getJson<{ displayName: string }>(
            `/api/customers/${encodeURIComponent(customerId)}`,
          )
        ).displayName,
      getArticleName: async (articleId) =>
        (await api.getJson<{ name: string }>(`/api/articles/${encodeURIComponent(articleId)}`))
          .name,
      getReceiptPrint: (registerId, printId) =>
        api.getJson<ReceiptPrintResult>(
          `/api/pos/registers/${encodeURIComponent(registerId)}/receipt-prints/${encodeURIComponent(printId)}`,
        ),
      printReceipt: async (registerId, transactionId, printId) => {
        const { data } = await api.send<ReceiptPrintResult>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/transactions/${encodeURIComponent(transactionId)}/receipt-prints`,
          { body: { printId } },
        );
        return data as ReceiptPrintResult;
      },
      getReceiptImage: (registerId, transactionId) =>
        api.sendForBlob(
          "GET",
          `/api/pos/registers/${encodeURIComponent(registerId)}/transactions/${encodeURIComponent(transactionId)}/receipt`,
        ),
      closeDay: async (registerId, input) => {
        const { data } = await api.send<DayClosing>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/closings`,
          { body: input },
        );
        return data as DayClosing;
      },
      lookupCustomerCard: async (cardNumber) => {
        try {
          const customer = await api.send<TillCustomer>("POST", "/api/customers/card-lookup", {
            body: { cardNumber },
          });
          return { kind: "customer", customer: customer.data as TillCustomer };
        } catch (error: unknown) {
          if (error instanceof NotFoundError && error.code === "unknownCard") {
            return { kind: "unknown" };
          }
          if (error instanceof ConflictError && error.code === "customerInactive") {
            return { kind: "inactive", displayName: error.displayName ?? "" };
          }
          throw error;
        }
      },
      searchCustomers: async (term) => {
        const { data } = await api.send<TillCustomer[]>("POST", "/api/customers/search", {
          body: { term },
        });
        return data as TillCustomer[];
      },
      printDayReport: async (registerId, date) => {
        const { data } = await api.send<PrintOutcome>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/closings/${encodeURIComponent(date)}/day-report-prints`,
        );
        return data as PrintOutcome;
      },
    }),
    [api],
  );
}
