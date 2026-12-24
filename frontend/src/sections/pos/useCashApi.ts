import { useMemo } from "react";
import { createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type { components } from "../../api/schema";
import type { CancelSaleInput, CashMovementInput, RegisterTransactionDetails } from "./types";

/** The answer of `POST /api/registers/{id}/special-receipts` (schema `SpecialReceiptResult`). */
export type SpecialReceiptResult = components["schemas"]["SpecialReceiptResult"];

/** Typed calls of the cash movements (deposit, withdrawal) and of the cancellation of a sale (feature 010, US5 and US7). */
export interface CashApi {
  /** Records a deposit or a withdrawal; refusals (`insufficientCash`, `dayClosed`, …) are a `ConflictError`. */
  recordCashMovement(
    registerId: string,
    input: CashMovementInput,
  ): Promise<RegisterTransactionDetails>;
  /** Records a null receipt (`kind: null`, feature 012): checks the signature unit and the printer, books nothing. */
  recordNullReceipt(registerId: string, id: string): Promise<SpecialReceiptResult>;
  /** Records the cancellation (Storno) of a sale; refusals (`alreadyCancelled`, `locationInactive`, …) are a `ConflictError`. */
  cancelSale(
    registerId: string,
    transactionId: string,
    input: CancelSaleInput,
  ): Promise<RegisterTransactionDetails>;
}

/** The cash API client, built from the signed-in session like `usePosApi`. */
export function useCashApi(): CashApi {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  return useMemo<CashApi>(
    () => ({
      recordCashMovement: async (registerId, input) => {
        const { data } = await api.send<RegisterTransactionDetails>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/cash-movements`,
          { body: input },
        );
        return data as RegisterTransactionDetails;
      },
      recordNullReceipt: async (registerId, id) => {
        const { data } = await api.send<SpecialReceiptResult>(
          "POST",
          `/api/registers/${encodeURIComponent(registerId)}/special-receipts`,
          { body: { id, kind: "null" } },
        );
        return data as SpecialReceiptResult;
      },
      cancelSale: async (registerId, transactionId, input) => {
        const { data } = await api.send<RegisterTransactionDetails>(
          "POST",
          `/api/pos/registers/${encodeURIComponent(registerId)}/transactions/${encodeURIComponent(transactionId)}/cancel`,
          { body: input },
        );
        return data as RegisterTransactionDetails;
      },
    }),
    [api],
  );
}
