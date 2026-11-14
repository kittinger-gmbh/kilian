import { useMemo } from "react";
import { createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type {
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
    query: { date?: string; page: number },
  ): Promise<RegisterOverview>;
  getTransaction(registerId: string, transactionId: string): Promise<RegisterTransactionDetails>;
  lookup(input: string): Promise<LookupResult>;
  recordSale(registerId: string, sale: SaleInput): Promise<RegisterTransactionDetails>;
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
