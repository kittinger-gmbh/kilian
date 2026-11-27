import { useCallback, useMemo } from "react";
import { ConflictError, NotFoundError, createApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type { components } from "../../api/schema";
import type { PrinterDetails } from "./types";

/** Schema `QueueClearResult`. */
type QueueClearResult = components["schemas"]["QueueClearResult"];

/** Outcome of `POST /api/printers/{id}/queue/clear` (schema `QueueClearResult`). */
export type QueueClearOutcome =
  | { kind: "done"; removedJobs: number; removedLabels: number }
  | { kind: "failed" }
  | { kind: "unknown" }
  /** 409 `printerUnavailable`: the printer is not connected. */
  | { kind: "notConnected" }
  /** 404: the printer was deleted meanwhile. */
  | { kind: "gone" }
  | { kind: "error" };

export interface UsePrinterQueue {
  /** One printer with its queue (`GET /api/printers/{id}`), rejects with `NotFoundError` when it does not exist. */
  get: (id: string) => Promise<PrinterDetails>;
  /** Clears the KILIAN jobs of the printer's queue; no If-Match (a command, not a change of the printer). */
  clearQueue: (id: string) => Promise<QueueClearOutcome>;
}

/** Reads one printer and clears its queue (ui-routes.md "Queue"). */
export function usePrinterQueue(): UsePrinterQueue {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );

  const get = useCallback(
    async (id: string): Promise<PrinterDetails> => {
      const { data } = await api.send<PrinterDetails>(
        "GET",
        `/api/printers/${encodeURIComponent(id)}`,
      );
      if (data === undefined) {
        throw new Error("empty printer response");
      }
      return data;
    },
    [api],
  );

  const clearQueue = useCallback(
    async (id: string): Promise<QueueClearOutcome> => {
      try {
        const { data } = await api.send<QueueClearResult>(
          "POST",
          `/api/printers/${encodeURIComponent(id)}/queue/clear`,
        );
        if (data?.outcome === "done") {
          return {
            kind: "done",
            removedJobs: Number(data.removedJobs ?? 0),
            removedLabels: Number(data.removedLabels ?? 0),
          };
        }
        if (data?.outcome === "failed") return { kind: "failed" };
        if (data?.outcome === "unknown") return { kind: "unknown" };
        return { kind: "error" };
      } catch (error) {
        if (error instanceof ConflictError && error.code === "printerUnavailable") {
          return { kind: "notConnected" };
        }
        if (error instanceof NotFoundError) return { kind: "gone" };
        return { kind: "error" };
      }
    },
    [api],
  );

  return { get, clearQueue };
}
