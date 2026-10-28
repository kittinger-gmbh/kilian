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
import type { TaxRateInput, TaxRateSubmitResult } from "./TaxRateFormDialog";
import type { TaxRateListItem } from "./TaxRateList";

type TaxRateDto = components["schemas"]["TaxRate"];

export type TaxRatesState =
  | { status: "loading" }
  | { status: "ready"; rates: TaxRateListItem[] }
  | { status: "error"; network: boolean; traceId?: string };

/** Outcome of a status change or delete; `inUse` (delete only) carries how many accounts use the rate. */
export type WriteResult =
  { kind: "saved" | "conflict" | "gone" | "failed" } | { kind: "inUse"; count: number };

function toItem(rate: TaxRateDto): TaxRateListItem {
  return {
    ...rate,
    percentage: Number(rate.percentage),
    proceedsAccountCount: Number(rate.proceedsAccountCount),
  };
}

/** Loads the tax rate list and writes through the API client; the list is refreshed after every write. */
export function useTaxRates() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<TaxRatesState>({ status: "loading" });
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
        const rates = (await api.getJson<TaxRateDto[]>("/api/tax-rates")).map(toItem);
        if (active.current) {
          setState({ status: "ready", rates });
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

  const create = useCallback(
    async (input: TaxRateInput): Promise<TaxRateSubmitResult> => {
      try {
        await api.send<TaxRateDto>("POST", "/api/tax-rates", { body: input });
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
        api.send<TaxRateDto>("PUT", `/api/tax-rates/${encodeURIComponent(id)}/active`, {
          body: { isActive },
          etag,
        }),
      ),
    [api, write],
  );

  const remove = useCallback(
    (id: string, etag: string) =>
      write(() => api.send<void>("DELETE", `/api/tax-rates/${encodeURIComponent(id)}`, { etag })),
    [api, write],
  );

  return { state, reload, create, setActive, remove };
}
