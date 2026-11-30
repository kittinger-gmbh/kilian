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
import type {
  AccountOption,
  CardTerminalOption,
  EditableRegister,
  LocationOption,
} from "./RegisterFormDialog";
import { useActiveCardTerminals } from "../cardTerminals/useCardTerminals";
import type { RegisterDetailsDto, RegisterDto, RegisterInput } from "./types";

export type RegistersState =
  | { status: "loading" }
  | { status: "ready"; registers: RegisterDto[] }
  | { status: "error"; network: boolean; traceId?: string };

/**
 * Outcome of a write: `refused` carries the 409 `code` (`dayOpen`, `hasRegisterTransactions`, `accountLocked`),
 * `invalid` the field errors of a 400/409 with `errors`.
 */
export type RegisterWriteResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "refused"; code: string }
  | { kind: "failed" };

interface StockLocationDto {
  id: string;
  name: string;
  isActive: boolean;
}

type AccountDto = components["schemas"]["ProceedsAccount"];

function toRegister(register: RegisterDto): RegisterDto {
  return { ...register, balance: Number(register.balance) };
}

/** Loads the registers and writes through the API client; the list is refreshed after every write. */
export function useRegisters() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<RegistersState>({ status: "loading" });
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);

  /** Fetches the list. A failed refresh while a list is shown keeps that list. */
  const fetchList = useCallback(
    async (showLoading: boolean) => {
      if (showLoading) {
        setState({ status: "loading" });
      }
      try {
        const registers = (await api.getJson<RegisterDto[]>("/api/registers")).map(toRegister);
        if (active.current) {
          setState({ status: "ready", registers });
        }
      } catch (error) {
        if (error instanceof SessionExpiredError || !active.current) {
          return;
        }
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
    void fetchList(false);
  }, [fetchList]);

  const reload = useCallback(() => fetchList(true), [fetchList]);

  /** Runs one write, maps the refusals and refreshes the list (except after a validation error). */
  const write = useCallback(
    async (request: () => Promise<unknown>): Promise<RegisterWriteResult> => {
      let result: RegisterWriteResult;
      try {
        await request();
        result = { kind: "saved" };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        if (error instanceof PreconditionFailedError) {
          result = { kind: "conflict" };
        } else if (error instanceof NotFoundError) {
          result = { kind: "gone" };
        } else if (error instanceof ConflictError && error.code) {
          result = { kind: "refused", code: error.code };
        } else {
          return { kind: "failed" };
        }
      }
      await fetchList(false);
      return result;
    },
    [fetchList],
  );

  /** One register with its ETag (the header wins; it is what If-Match needs). */
  const get = useCallback(
    async (id: string): Promise<RegisterDetailsDto> => {
      const { data, etag } = await api.send<RegisterDetailsDto>(
        "GET",
        `/api/registers/${encodeURIComponent(id)}`,
      );
      if (data === undefined) {
        throw new Error("empty register response");
      }
      return { ...data, etag: etag ?? data.etag };
    },
    [api],
  );

  const loadLocations = useCallback(
    async (): Promise<LocationOption[]> =>
      (await api.getJson<StockLocationDto[]>("/api/stock-locations")).map((location) => ({
        id: location.id,
        name: location.name,
        isActive: location.isActive,
      })),
    [api],
  );

  /** The asset accounts (2000 to 2999) only: a register never takes a proceeds account. */
  const loadAccounts = useCallback(
    async (): Promise<AccountOption[]> =>
      (await api.getJson<AccountDto[]>("/api/proceeds-accounts"))
        .filter((a) => a.kind === "asset")
        .map((a) => ({
          id: a.id,
          accountNumber: Number(a.accountNumber),
          name: a.name,
          isActive: a.isActive,
        })),
    [api],
  );

  /** The active card terminals a register can take (feature 013). */
  const loadCardTerminals: () => Promise<CardTerminalOption[]> = useActiveCardTerminals();

  const loadRegister = useCallback(
    async (id: string): Promise<EditableRegister> => {
      const dto = await get(id);
      return {
        name: dto.name,
        location: dto.location,
        account: { ...dto.account, accountNumber: Number(dto.account.accountNumber) },
        hasTransactions: dto.hasTransactions,
        cardTerminal: dto.cardTerminal ?? null,
        etag: dto.etag,
      };
    },
    [get],
  );

  const history = useCallback(
    (id: string) => api.getJson<HistoryEntry[]>(`/api/registers/${encodeURIComponent(id)}/history`),
    [api],
  );

  /** Creates (no `id`) or edits (`id` and `etag`, sent as If-Match) a register. */
  const save = useCallback(
    (input: RegisterInput, id?: string, etag?: string): Promise<RegisterWriteResult> =>
      write(() =>
        id === undefined
          ? api.send<RegisterDto>("POST", "/api/registers", { body: input })
          : api.send<RegisterDto>("PUT", `/api/registers/${encodeURIComponent(id)}`, {
              body: input,
              etag,
            }),
      ),
    [api, write],
  );

  const setActive = useCallback(
    (id: string, isActive: boolean, etag: string) =>
      write(() =>
        api.send<RegisterDto>("PUT", `/api/registers/${encodeURIComponent(id)}/active`, {
          body: { isActive },
          etag,
        }),
      ),
    [api, write],
  );

  const remove = useCallback(
    (id: string, etag: string) =>
      write(() => api.send<void>("DELETE", `/api/registers/${encodeURIComponent(id)}`, { etag })),
    [api, write],
  );

  return {
    state,
    reload,
    save,
    setActive,
    remove,
    loadLocations,
    loadAccounts,
    loadCardTerminals,
    loadRegister,
    history,
    get,
  };
}
