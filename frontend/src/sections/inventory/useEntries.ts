import { useCallback, useEffect, useRef, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, NetworkError, SessionExpiredError } from "../../api/client";
import { useInventoryApi } from "./runApi";
import type { InventoryEntry, InventoryEntryPage } from "./types";

export interface EntriesError {
  network: boolean;
  traceId?: string;
}

interface Answer {
  key: string;
  data: InventoryEntryPage | null;
  error: EntriesError | null;
}

/** How long a new row carries the "Neu" marker. */
export const NEW_MARKER_MS = 2000;
const PAGE_SIZE = 25;

function parsePage(value: string | null): number {
  const page = Number(value);
  return Number.isInteger(page) && page >= 1 ? page : 1;
}

/**
 * The entries of a run, newest first, 25 per page (`GET /api/inventory-runs/{id}/entries?page=n`). The page lives in the
 * address (`page`). `addSaved` puts an entry the scan queue got back on top of page 1 without another request (and marks
 * it "Neu" for 2 s); a retry that answers with an entry already shown replaces it.
 */
export function useEntries(runId: string) {
  const api = useInventoryApi();
  const [searchParams, setSearchParams] = useSearchParams();
  const page = parsePage(searchParams.get("page"));
  const [attempt, setAttempt] = useState(0);
  const key = `${attempt}:${runId}:${page}`;
  const [answer, setAnswer] = useState<Answer | null>(null);
  const [newIds, setNewIds] = useState<ReadonlySet<string>>(new Set());
  const timers = useRef(new Set<number>());
  const pageRef = useRef(page);
  useEffect(() => {
    pageRef.current = page;
  }, [page]);

  useEffect(() => {
    const controller = new AbortController();
    const path = `/api/inventory-runs/${encodeURIComponent(runId)}/entries?page=${page}`;
    api.getJson<InventoryEntryPage>(path, { signal: controller.signal }).then(
      (data) => {
        if (!controller.signal.aborted) {
          setAnswer({ key, data, error: null });
        }
      },
      (error: unknown) => {
        if (controller.signal.aborted || error instanceof SessionExpiredError) {
          return;
        }
        setAnswer((current) => ({
          key,
          data: current?.data ?? null,
          error: {
            network: error instanceof NetworkError,
            traceId: error instanceof ApiError ? error.traceId : undefined,
          },
        }));
      },
    );
    return () => controller.abort();
  }, [api, key, runId, page]);

  useEffect(() => {
    const active = timers.current;
    return () => {
      active.forEach((timer) => window.clearTimeout(timer));
      active.clear();
    };
  }, []);

  const setPage = useCallback(
    (next: number) => {
      setSearchParams(next <= 1 ? {} : { page: String(next) }, { replace: true });
    },
    [setSearchParams],
  );

  const addSaved = useCallback((entry: InventoryEntry) => {
    setAnswer((current) => {
      if (!current?.data) {
        return current;
      }
      const data = current.data;
      const known = data.items.some((item) => item.id === entry.id);
      if (known) {
        return {
          ...current,
          data: { ...data, items: data.items.map((item) => (item.id === entry.id ? entry : item)) },
        };
      }
      const matchCount = data.matchCount + 1;
      const pageCount = Math.max(1, Math.ceil(matchCount / PAGE_SIZE));
      const items = pageRef.current === 1 ? [entry, ...data.items].slice(0, PAGE_SIZE) : data.items;
      return { ...current, data: { ...data, items, matchCount, pageCount } };
    });
    setNewIds((current) => new Set(current).add(entry.id));
    const timer = window.setTimeout(() => {
      timers.current.delete(timer);
      setNewIds((current) => {
        const next = new Set(current);
        next.delete(entry.id);
        return next;
      });
    }, NEW_MARKER_MS);
    timers.current.add(timer);
  }, []);

  const reload = useCallback(() => setAttempt((n) => n + 1), []);

  return {
    page,
    setPage,
    data: answer?.data ?? null,
    error: answer?.error ?? null,
    loading: answer?.key !== key,
    newIds,
    addSaved,
    reload,
  };
}
