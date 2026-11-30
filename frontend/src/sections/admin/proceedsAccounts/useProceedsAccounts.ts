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
import type { components } from "../../../api/schema";
import { useAuth } from "../../../auth/authContext";
import type {
  EditableAccount,
  ProceedsAccountSubmitResult,
  TaxRateOption,
} from "./ProceedsAccountFormDialog";
import type { ProceedsAccountListItem } from "./ProceedsAccountList";
import type { AccountDto } from "./types";

type TaxRateDto = components["schemas"]["TaxRate"];

export type ProceedsAccountsState =
  | { status: "loading" }
  | { status: "ready"; accounts: ProceedsAccountListItem[] }
  | { status: "error"; network: boolean; traceId?: string };

/** The item that stops a reactivation (always a tax rate for accounts). */
export interface Blocker {
  type: string;
  id: string;
  label: string;
}

/**
 * Outcome of a status change or delete: `inUse` (delete only) carries how many categories use the
 * account, `blocked` (reactivation only) the deactivated tax rate that has to be reactivated first.
 */
export type WriteResult =
  | { kind: "saved" | "conflict" | "gone" | "failed" }
  | { kind: "inUse"; count: number }
  | { kind: "blocked"; blockedBy: Blocker };

/** Asset accounts (2000 to 2999) take no tax rate; proceeds accounts (4000 to 4999) need one. */
export interface ProceedsAccountCreateInput {
  accountNumber: number;
  name: string;
  taxRateId?: string;
}

function toItem(account: AccountDto): ProceedsAccountListItem {
  return {
    ...account,
    accountNumber: Number(account.accountNumber),
    categoryCount: Number(account.categoryCount),
    taxRate: account.taxRate
      ? { ...account.taxRate, percentage: Number(account.taxRate.percentage) }
      : null,
  };
}

/** Loads the account list and writes through the API client; the list is refreshed after every write. */
export function useProceedsAccounts() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<ProceedsAccountsState>({ status: "loading" });
  /** `null` until the tax rates are known; `false` disables adding (no active rate to choose). */
  const [hasActiveTaxRate, setHasActiveTaxRate] = useState<boolean | null>(null);
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);

  /** The active tax rates, highest first; also keeps `hasActiveTaxRate` current. */
  const loadTaxRates = useCallback(async (): Promise<TaxRateOption[]> => {
    const rates = (await api.getJson<TaxRateDto[]>("/api/tax-rates"))
      .filter((r) => r.isActive)
      .map((r) => ({ id: r.id, percentage: Number(r.percentage) }))
      .sort((a, b) => b.percentage - a.percentage);
    if (active.current) {
      setHasActiveTaxRate(rates.length > 0);
    }
    return rates;
  }, [api]);

  /** Fetches the list. A failed refresh while a list is shown keeps that list. */
  const fetchList = useCallback(
    async (showLoading: boolean) => {
      if (showLoading) {
        setState({ status: "loading" });
      }
      try {
        const accounts = (await api.getJson<AccountDto[]>("/api/proceeds-accounts"))
          .map(toItem)
          .sort((a, b) => a.accountNumber - b.accountNumber);
        if (active.current) {
          setState({ status: "ready", accounts });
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
    // A failure here leaves the add button enabled; the server checks the tax rate anyway.
    loadTaxRates().catch(() => undefined);
  }, [fetchList, loadTaxRates]);

  const reload = useCallback(() => fetchList(true), [fetchList]);

  const loadAccount = useCallback(
    async (id: string): Promise<EditableAccount> => {
      const dto = await api.getJson<AccountDto>(`/api/proceeds-accounts/${encodeURIComponent(id)}`);
      const item = toItem(dto);
      return {
        accountNumber: item.accountNumber,
        name: item.name,
        kind: item.kind,
        taxRate: item.taxRate,
        etag: item.etag,
      };
    },
    [api],
  );

  const create = useCallback(
    async (input: ProceedsAccountCreateInput): Promise<ProceedsAccountSubmitResult> => {
      try {
        await api.send<AccountDto>("POST", "/api/proceeds-accounts", { body: input });
        await fetchList(false);
        return { kind: "saved" };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        return { kind: "failed" };
      }
    },
    [api, fetchList],
  );

  /** Renames with If-Match. 412 -> "conflict" (caller re-reads), 404 -> "gone" (list is refreshed). */
  const update = useCallback(
    async (
      id: string,
      input: { name: string },
      etag: string,
    ): Promise<ProceedsAccountSubmitResult> => {
      try {
        await api.send<AccountDto>("PUT", `/api/proceeds-accounts/${encodeURIComponent(id)}`, {
          body: input,
          etag,
        });
        await fetchList(false);
        return { kind: "saved" };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        if (error instanceof PreconditionFailedError) {
          return { kind: "conflict" };
        }
        if (error instanceof NotFoundError) {
          await fetchList(false);
          return { kind: "gone" };
        }
        return { kind: "failed" };
      }
    },
    [api, fetchList],
  );

  /** Maps 412/404/409 to a result; every outcome except "failed" refreshes the list. */
  const write = useCallback(
    async (request: () => Promise<unknown>): Promise<WriteResult> => {
      let result: WriteResult;
      try {
        await request();
        result = { kind: "saved" };
      } catch (error) {
        if (error instanceof PreconditionFailedError) {
          result = { kind: "conflict" };
        } else if (error instanceof NotFoundError) {
          result = { kind: "gone" };
        } else if (error instanceof ConflictError && error.code === "inUse") {
          result = { kind: "inUse", count: error.count ?? 0 };
        } else if (error instanceof ConflictError && error.code === "reactivationBlocked") {
          if (!error.blockedBy) {
            return { kind: "failed" };
          }
          result = { kind: "blocked", blockedBy: error.blockedBy };
        } else {
          return { kind: "failed" };
        }
      }
      await fetchList(false);
      return result;
    },
    [fetchList],
  );

  const setActive = useCallback(
    (id: string, isActive: boolean, etag: string) =>
      write(() =>
        api.send<AccountDto>("PUT", `/api/proceeds-accounts/${encodeURIComponent(id)}/active`, {
          body: { isActive },
          etag,
        }),
      ),
    [api, write],
  );

  const remove = useCallback(
    (id: string, etag: string) =>
      write(() =>
        api.send<void>("DELETE", `/api/proceeds-accounts/${encodeURIComponent(id)}`, { etag }),
      ),
    [api, write],
  );

  return {
    state,
    reload,
    create,
    update,
    setActive,
    remove,
    loadTaxRates,
    loadAccount,
    hasActiveTaxRate,
  };
}
