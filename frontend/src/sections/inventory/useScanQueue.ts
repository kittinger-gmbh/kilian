import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError, ConflictError, NetworkError, SessionExpiredError } from "../../api/client";
import { useInventoryApi } from "./runApi";
import type { InventoryEntrySaved } from "./types";

/** What the server answered for one scan: the saved entry, or a refusal (409/422) with its code. */
export type ScanResult =
  | { kind: "saved"; input: string; entryId: string; entry: InventoryEntrySaved }
  /** `articleName`: the commission article of a `commissionArticle` refusal (feature 017, FR-017). */
  | { kind: "refused"; input: string; entryId: string; code: string; articleName?: string };

export interface ScanQueueOptions {
  runId: string;
  /** Once per scan the server answered (201, 200, 409, 422). */
  onResult(result: ScanResult): void;
  /** Once per scan whose requests all failed. */
  onFailure(input: string): void;
}

/** One attempt and three retries (research R10). */
const MAX_ATTEMPTS = 4;
const RETRY_DELAY_MS = 500;

interface Scan {
  entryId: string;
  input: string;
  done?: (saved: boolean) => void;
}

/**
 * The scan queue of the capture page (research R10): `enqueue` returns at once; the scans are posted one at a time, in
 * input order. A lost connection retries the same client id (so a lost answer cannot count a scan twice), then
 * `onFailure` is called and the queue goes on. `pending` counts the scans not answered yet, the one in flight included.
 */
export function useScanQueue(options: ScanQueueOptions): {
  enqueue(input: string, done?: (saved: boolean) => void): void;
  pending: number;
} {
  const api = useInventoryApi();
  const [pending, setPending] = useState(0);
  const queue = useRef<Scan[]>([]);
  const running = useRef(false);
  const alive = useRef(true);
  const latest = useRef(options);
  useEffect(() => {
    latest.current = options;
  });
  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const send = useCallback(
    async (scan: Scan): Promise<ScanResult | null> => {
      const path = `/api/inventory-runs/${encodeURIComponent(latest.current.runId)}/scans`;
      for (let attempt = 1; attempt <= MAX_ATTEMPTS; attempt++) {
        try {
          const { data } = await api.send<InventoryEntrySaved>("POST", path, {
            body: { entryId: scan.entryId, ean: scan.input },
          });
          if (data) {
            return { kind: "saved", input: scan.input, entryId: scan.entryId, entry: data };
          }
          return null;
        } catch (error) {
          if (error instanceof ConflictError) {
            return {
              kind: "refused",
              input: scan.input,
              entryId: scan.entryId,
              code: error.code ?? "",
              articleName: error.articleName,
            };
          }
          const retryable =
            error instanceof NetworkError || (error instanceof ApiError && error.status >= 500);
          if (error instanceof SessionExpiredError || !retryable || attempt === MAX_ATTEMPTS) {
            return null;
          }
          await new Promise((resolve) => setTimeout(resolve, RETRY_DELAY_MS));
        }
      }
      return null;
    },
    [api],
  );

  const drain = useCallback(async () => {
    if (running.current) {
      return;
    }
    running.current = true;
    try {
      let scan = queue.current.shift();
      while (scan && alive.current) {
        const result = await send(scan);
        if (!alive.current) {
          return;
        }
        setPending((n) => n - 1);
        if (result) {
          latest.current.onResult(result);
        } else {
          latest.current.onFailure(scan.input);
        }
        scan.done?.(result?.kind === "saved");
        scan = queue.current.shift();
      }
    } finally {
      running.current = false;
    }
  }, [send]);

  const enqueue = useCallback(
    (input: string, done?: (saved: boolean) => void) => {
      queue.current.push({ entryId: crypto.randomUUID(), input, done });
      setPending((n) => n + 1);
      void drain();
    },
    [drain],
  );

  return { enqueue, pending };
}
