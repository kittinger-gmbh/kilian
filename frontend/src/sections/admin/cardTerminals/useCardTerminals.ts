import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  ApiError,
  ConflictError,
  NetworkError,
  NotFoundError,
  PreconditionFailedError,
  SessionExpiredError,
  ValidationError,
  createApiClient,
} from "../../../api/client";
import { useAuth } from "../../../auth/authContext";
import type { components } from "../../../api/schema";
import type { HistoryEntry } from "../../../components/HistoryList";

export type CardTerminalDto = components["schemas"]["CardTerminal"];
export type CardTerminalDetailsDto = components["schemas"]["CardTerminalDetails"];
export type CardTerminalSummaryDto = components["schemas"]["CardTerminalSummary"];
export type CardTerminalPinDto = components["schemas"]["CardTerminalPin"];

/** A terminal with the ETag of its read or write (sent back as If-Match). */
export interface CardTerminalWithEtag {
  details: CardTerminalDetailsDto;
  etag: string;
}

/**
 * Outcome of a write. `refused` carries the refusal `code` of a 409 (`pairingCodeInvalid`, `terminalOffline`,
 * `serviceUnavailable`, `configuration`, `terminalAssigned` with `registers`, `cardPaymentRunning`, `pinUnavailable`, `menuLockUnavailable`),
 * `invalid` the field codes of a 400 (`name`: `duplicate`, `required`, …), `conflict` is 412, `gone` is 404.
 */
export type CardTerminalWriteResult =
  | ({ kind: "saved" } & CardTerminalWithEtag)
  | { kind: "refused"; code: string }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "failed" };

/** Outcome of "Entfernen": `deleted`, or the failure of the write. */
export type CardTerminalFailure = Exclude<CardTerminalWriteResult, { kind: "saved" }>;

/** Outcome of "Entfernen": `deleted`, or the failure of the write. */
export type RemoveResult = { kind: "deleted" } | CardTerminalFailure;

/** Outcome of reading or renewing a PIN; the PIN is handed to the caller only, never stored here. */
export type PinResult = { kind: "pin"; pin: string } | CardTerminalWriteResult;

export type CardTerminalListState =
  | { status: "loading" }
  | { status: "ready"; terminals: CardTerminalDto[] }
  | { status: "error"; network: boolean; traceId?: string };

function mapFailure(error: unknown): CardTerminalFailure {
  if (error instanceof ValidationError) {
    return { kind: "invalid", errors: error.errors };
  }
  if (error instanceof PreconditionFailedError) {
    return { kind: "conflict" };
  }
  if (error instanceof NotFoundError) {
    return { kind: "gone" };
  }
  if (error instanceof ConflictError && error.code) {
    return { kind: "refused", code: error.code };
  }
  return { kind: "failed" };
}

/**
 * The terminal list of the admin page, read with every terminal (deactivated ones included; the page filters them).
 * It refreshes every `pollMs` while the tab is visible (ui-routes.md "Admin: terminal list": 15 s).
 */
export function useCardTerminalList(pollMs: number) {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<CardTerminalListState>({ status: "loading" });
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);

  const load = useCallback(
    async (showLoading: boolean) => {
      if (showLoading) setState({ status: "loading" });
      try {
        const terminals = await api.getJson<CardTerminalDto[]>(
          "/api/card-terminals?includeInactive=true",
        );
        if (active.current) setState({ status: "ready", terminals });
      } catch (error) {
        if (error instanceof SessionExpiredError || !active.current) return;
        setState((current) =>
          current.status === "ready" && !showLoading
            ? current
            : {
                status: "error",
                network: error instanceof NetworkError,
                traceId: error instanceof ApiError ? error.traceId : undefined,
              },
        );
      }
    },
    [api],
  );

  useEffect(() => {
    void load(true);
    const timer = setInterval(() => {
      if (document.visibilityState !== "hidden") void load(false);
    }, pollMs);
    return () => clearInterval(timer);
  }, [load, pollMs]);

  const reload = useCallback(() => load(true), [load]);
  const refresh = useCallback(() => load(false), [load]);
  return { state, reload, refresh };
}

/** Terminals a register can take (active only), for the register form. */
export function useActiveCardTerminals() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  return useCallback(async (): Promise<CardTerminalSummaryDto[]> => {
    const terminals = await api.getJson<CardTerminalDto[]>("/api/card-terminals");
    return terminals
      .filter((terminal) => terminal.isActive)
      .map((terminal) => ({ id: terminal.id, name: terminal.name, status: terminal.status }));
  }, [api]);
}

/** Reads and writes one set of card terminal endpoints for the admin pages (`cardTerminals.manage`). */
export function useCardTerminalsAdmin() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const base = "/api/card-terminals";

  /** One terminal with its ETag. Rejects with `NotFoundError` when it does not exist. */
  const get = useCallback(
    async (id: string): Promise<CardTerminalWithEtag> => {
      const { data, etag } = await api.send<CardTerminalDetailsDto>(
        "GET",
        `${base}/${encodeURIComponent(id)}`,
      );
      if (data === undefined) throw new Error("empty card terminal response");
      return { details: data, etag: etag ?? data.etag };
    },
    [api],
  );

  /** Pairs a terminal (`POST`); the answer carries its ETag for the details page. */
  const add = useCallback(
    async (input: { name: string; pairingCode: string }): Promise<CardTerminalWriteResult> => {
      try {
        const { data, etag } = await api.send<CardTerminalDetailsDto>("POST", base, {
          body: input,
        });
        if (data === undefined) return { kind: "failed" };
        return { kind: "saved", details: data, etag: etag ?? data.etag };
      } catch (error) {
        return mapFailure(error);
      }
    },
    [api],
  );

  /** Writes with If-Match and returns the details the server answers with. */
  const write = useCallback(
    async (request: () => Promise<{ data?: CardTerminalDetailsDto; etag?: string | null }>) => {
      try {
        const { data, etag } = await request();
        if (data === undefined) return { kind: "failed" } as const;
        return { kind: "saved", details: data, etag: etag ?? data.etag } as const;
      } catch (error) {
        return mapFailure(error);
      }
    },
    [],
  );

  const rename = useCallback(
    (id: string, name: string, etag: string): Promise<CardTerminalWriteResult> =>
      write(() =>
        api.send<CardTerminalDetailsDto>("PUT", `${base}/${encodeURIComponent(id)}`, {
          body: { name },
          etag,
        }),
      ),
    [api, write],
  );

  const setActive = useCallback(
    (id: string, isActive: boolean, etag: string): Promise<CardTerminalWriteResult> =>
      write(() =>
        api.send<CardTerminalDetailsDto>("PUT", `${base}/${encodeURIComponent(id)}/active`, {
          body: { isActive },
          etag,
        }),
      ),
    [api, write],
  );

  /**
   * "Menüsperre erneut versuchen" and "Menüsperre aktivieren" (R17): the answer is 200 whatever SumUp said. The lock is on
   * when `details.menuLock.state === "active"`; otherwise the unchanged details show why (`unavailable`, `unknown` + error).
   */
  const retryMenuLock = useCallback(
    (id: string, etag: string): Promise<CardTerminalWriteResult> =>
      write(() =>
        api.send<CardTerminalDetailsDto>("POST", `${base}/${encodeURIComponent(id)}/menu-lock`, {
          etag,
        }),
      ),
    [api, write],
  );

  /** "PIN anzeigen": the PIN of the terminal, recorded in the history. Never cached. */
  const revealPin = useCallback(
    async (id: string): Promise<PinResult> => {
      try {
        const { data } = await api.send<CardTerminalPinDto>(
          "GET",
          `${base}/${encodeURIComponent(id)}/pin`,
        );
        if (data === undefined) return { kind: "failed" };
        return { kind: "pin", pin: data.pin };
      } catch (error) {
        return mapFailure(error);
      }
    },
    [api],
  );

  /** "PIN neu erzeugen": a new PIN is set at the terminal (If-Match with the ETag that was read). */
  const renewPin = useCallback(
    async (id: string, etag: string): Promise<PinResult> => {
      try {
        const { data } = await api.send<CardTerminalPinDto>(
          "POST",
          `${base}/${encodeURIComponent(id)}/pin`,
          { etag },
        );
        if (data === undefined) return { kind: "failed" };
        return { kind: "pin", pin: data.pin };
      } catch (error) {
        return mapFailure(error);
      }
    },
    [api],
  );

  /** Unpairs at SumUp and deletes the terminal (If-Match). */
  const remove = useCallback(
    async (id: string, etag: string): Promise<RemoveResult> => {
      try {
        await api.send("DELETE", `${base}/${encodeURIComponent(id)}`, { etag });
        return { kind: "deleted" };
      } catch (error) {
        return mapFailure(error);
      }
    },
    [api],
  );

  const history = useCallback(
    (id: string) => api.getJson<HistoryEntry[]>(`${base}/${encodeURIComponent(id)}/history`),
    [api],
  );

  return {
    get,
    add,
    rename,
    setActive,
    retryMenuLock,
    revealPin,
    renewPin,
    remove,
    history,
  };
}
