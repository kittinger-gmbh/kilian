import { useCallback, useMemo, useRef, useState } from "react";
import { ConflictError, NotFoundError, createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type { LabelPrintOutcome, LabelPrintResult } from "../labels/types";

export interface UseCardLabelPrint {
  /**
   * Sends one card label print with a fresh `jobId` (feature 015, US6; contract `printCustomerCardLabels`). A call while another
   * runs is ignored and resolves `null`, so a repeated click prints once. The outcome is mapped as the 006 label print does.
   */
  print: (
    customerId: string,
    count: number,
    printerId: string,
  ) => Promise<LabelPrintOutcome | null>;
  busy: boolean;
}

/** Prints the card number of a customer as labels (`POST /api/customers/{id}/card-labels`). */
export function useCardLabelPrint(): UseCardLabelPrint {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const running = useRef(false);
  const [busy, setBusy] = useState(false);

  const print = useCallback(
    async (
      customerId: string,
      count: number,
      printerId: string,
    ): Promise<LabelPrintOutcome | null> => {
      if (running.current) return null;
      running.current = true;
      setBusy(true);
      try {
        const body = { jobId: crypto.randomUUID(), printerId, count };
        const { data } = await api.send<LabelPrintResult>(
          "POST",
          `/api/customers/${encodeURIComponent(customerId)}/card-labels`,
          { body },
        );
        if (!data) return { status: "error" };
        const articleCount = Number(data.articleCount);
        const labelCount = Number(data.labelCount);
        switch (data.outcome) {
          case "sent":
            return { status: "sent", articleCount, labelCount };
          case "failed":
            return {
              status: "failed",
              reason: data.reason ?? "printerError",
              articleCount,
              labelCount,
            };
          case "unknown":
            return { status: "unknown", articleCount, labelCount };
          default:
            return { status: "error" };
        }
      } catch (error) {
        if (error instanceof ConflictError && error.code === "printerUnavailable") {
          return { status: "printerUnavailable", printerStatus: error.printerStatus };
        }
        if (error instanceof ConflictError && error.code === "notLabelPrinter") {
          return { status: "notLabelPrinter" };
        }
        if (
          error instanceof ConflictError &&
          (error.code === "customerInactive" || error.code === "customerAnonymised")
        ) {
          return { status: "customerRefused", code: error.code };
        }
        if (error instanceof NotFoundError && error.code === "printerNotFound") {
          return { status: "printerNotFound" };
        }
        return { status: "error" };
      } finally {
        running.current = false;
        setBusy(false);
      }
    },
    [api],
  );

  return { print, busy };
}
