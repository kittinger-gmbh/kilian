import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  ApiError,
  NetworkError,
  SessionExpiredError,
  ValidationError,
  createApiClient,
} from "../../../api/client";
import { useResourceApi } from "../../../api/useResourceApi";
import { useAuth } from "../../../auth/authContext";
import {
  namedItemRefusals,
  type CorrectionDirection,
  type NamedItemConfig,
} from "./namedItemConfig";

/** One row of the list: `fixedKind` is only set on movement reasons. */
export interface NamedItem {
  id: string;
  name: string;
  isActive: boolean;
  etag: string;
  fixedKind?: string | null;
  /** Only set on movement reasons. */
  correctionDirection?: CorrectionDirection;
}

export type ListState =
  | { status: "loading" }
  | { status: "ready"; items: NamedItem[] }
  | { status: "error"; network: boolean; traceId?: string };

export type CreateResult =
  | { kind: "saved"; item?: NamedItem }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "failed" };

/** Loads the list of one kind and creates items; single-item writes go through `resource` (see useResourceApi). */
export function useNamedItems(config: NamedItemConfig) {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const resource = useResourceApi(config.base, namedItemRefusals);
  const [state, setState] = useState<ListState>({ status: "loading" });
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
        const items = await api.getJson<NamedItem[]>(config.base);
        if (active.current) {
          setState({ status: "ready", items });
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
    [api, config.base],
  );

  useEffect(() => {
    void fetchList(false);
  }, [fetchList]);

  const reload = useCallback(() => fetchList(true), [fetchList]);
  const refresh = useCallback(() => fetchList(false), [fetchList]);

  const create = useCallback(
    async (name: string, correctionDirection?: CorrectionDirection): Promise<CreateResult> => {
      try {
        const { data } = await api.send<NamedItem>("POST", config.base, {
          body: correctionDirection
            ? { name: name.trim(), correctionDirection }
            : { name: name.trim() },
        });
        await fetchList(false);
        return { kind: "saved", item: data ?? undefined };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        return { kind: "failed" };
      }
    },
    [api, config.base, fetchList],
  );

  return { state, reload, refresh, create, resource };
}
