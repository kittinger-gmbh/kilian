import { useCallback, useEffect, useMemo, useSyncExternalStore } from "react";
import { createApiClient, type ApiClient } from "../../api/client";
import { useAuth } from "../../auth/authContext";
import type { Printer } from "./types";

// One shared poll of GET /api/printers per interval (research R8): a page with many subscribers (twenty delivery lines)
// sends one request per tick. The poll is paused while the tab is hidden and refreshes at once when it is visible again.

interface Snapshot {
  printers: Printer[];
  /** A load has finished (successfully or not). */
  loaded: boolean;
  /** The last load failed; the printers of the last success are kept. */
  error: boolean;
}

interface Store {
  snapshot: Snapshot;
  subscribers: number;
  listeners: Set<() => void>;
  api: ApiClient | null;
  timer: ReturnType<typeof setInterval> | null;
  inflight: Promise<void> | null;
  stop: (() => void) | null;
}

const stores = new Map<number, Store>();

const isVisible = () => document.visibilityState !== "hidden";

function storeFor(interval: number): Store {
  let store = stores.get(interval);
  if (!store) {
    store = {
      snapshot: { printers: [], loaded: false, error: false },
      subscribers: 0,
      listeners: new Set(),
      api: null,
      timer: null,
      inflight: null,
      stop: null,
    };
    stores.set(interval, store);
  }
  return store;
}

function publish(store: Store, snapshot: Snapshot) {
  store.snapshot = snapshot;
  store.listeners.forEach((listener) => listener());
}

/** Loads the printers; a request that is already running is shared. */
function load(store: Store): Promise<void> {
  if (store.inflight) return store.inflight;
  const api = store.api;
  if (!api) return Promise.resolve();
  const request = api
    .getJson<Printer[]>("/api/printers")
    .then(
      (printers) => publish(store, { printers, loaded: true, error: false }),
      () => publish(store, { ...store.snapshot, loaded: true, error: true }),
    )
    .finally(() => {
      store.inflight = null;
    });
  store.inflight = request;
  return request;
}

function start(interval: number, store: Store) {
  const onVisibility = () => {
    if (isVisible()) void load(store);
  };
  document.addEventListener("visibilitychange", onVisibility);
  store.timer = setInterval(() => {
    if (isVisible()) void load(store);
  }, interval);
  store.stop = () => {
    document.removeEventListener("visibilitychange", onVisibility);
    if (store.timer !== null) clearInterval(store.timer);
    store.timer = null;
    store.stop = null;
  };
  if (isVisible()) void load(store);
}

function setApi(interval: number, api: ApiClient) {
  storeFor(interval).api = api;
}

function acquire(interval: number): () => void {
  const store = storeFor(interval);
  store.subscribers += 1;
  if (store.subscribers === 1) start(interval, store);
  return () => {
    store.subscribers -= 1;
    if (store.subscribers === 0) {
      store.stop?.();
      // A later page starts from "loading" instead of showing printers from a long time ago.
      stores.delete(interval);
    }
  };
}

export interface UsePrinters {
  printers: Printer[];
  labelPrinters: Printer[];
  defaultPrinter: Printer | undefined;
  /** Label printers that can take a job now (FR-020a). */
  available: Printer[];
  /** No answer yet. */
  loading: boolean;
  /** The last request failed (the previous printers are kept). */
  error: boolean;
  /** Reloads at once (after an action); resolves when the answer is in. */
  refresh: () => Promise<void>;
}

/**
 * The printers, polled every `interval` ms while the tab is visible. All subscribers with the same interval share one
 * poll (research R8): 5 s on printer pages, 15 s on the start page, lists and print dialogs, 30 s elsewhere.
 */
export function usePrinters(interval: number): UsePrinters {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );

  // The newest client serves the shared poll; set before the poll starts (effects run in order).
  useEffect(() => {
    setApi(interval, api);
  }, [interval, api]);
  useEffect(() => acquire(interval), [interval]);

  const snapshot = useSyncExternalStore(
    useCallback(
      (listener) => {
        const current = storeFor(interval);
        current.listeners.add(listener);
        return () => {
          current.listeners.delete(listener);
        };
      },
      [interval],
    ),
    () => storeFor(interval).snapshot,
  );

  const refresh = useCallback(() => load(storeFor(interval)), [interval]);

  return useMemo(() => {
    const labelPrinters = snapshot.printers.filter((printer) => printer.type === "label");
    return {
      printers: snapshot.printers,
      labelPrinters,
      defaultPrinter: labelPrinters.find((printer) => printer.isDefault),
      available: labelPrinters.filter((printer) => printer.available),
      loading: !snapshot.loaded,
      error: snapshot.error,
      refresh,
    };
  }, [snapshot, refresh]);
}
