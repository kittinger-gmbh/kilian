import { useCallback, useMemo, useRef, useState } from "react";
import { ConflictError, NotFoundError, createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type {
  LabelPrintItem,
  LabelPrintOutcome,
  LabelPrintRequest,
  LabelPrintResult,
} from "./types";

export interface UseLabelPrint {
  /**
   * Sends one print request with a fresh `jobId`. A call while another runs is ignored (FR-015) and resolves `null`.
   * The items are never changed, so the caller keeps what was entered and can send it again.
   * `printerId` is the label printer the job goes to (feature 011).
   */
  print: (items: LabelPrintItem[], printerId: string) => Promise<LabelPrintOutcome | null>;
  busy: boolean;
}

export function useLabelPrint(): UseLabelPrint {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const running = useRef(false);
  const [busy, setBusy] = useState(false);

  const print = useCallback(
    async (items: LabelPrintItem[], printerId: string): Promise<LabelPrintOutcome | null> => {
      if (running.current) return null;
      running.current = true;
      setBusy(true);
      try {
        const body = { jobId: crypto.randomUUID(), printerId, items } as LabelPrintRequest;
        const { data } = await api.send<LabelPrintResult>("POST", "/api/label-prints", { body });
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
        if (error instanceof ConflictError && error.code === "noEan") {
          return { status: "noEan", articleId: error.articleId };
        }
        if (error instanceof ConflictError && error.code === "priceTooHigh") {
          return { status: "priceTooHigh", articleId: error.articleId };
        }
        if (error instanceof ConflictError && error.code === "notLabelPrinter") {
          return { status: "notLabelPrinter" };
        }
        if (error instanceof ConflictError && error.code === "printerUnavailable") {
          return { status: "printerUnavailable", printerStatus: error.printerStatus };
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
