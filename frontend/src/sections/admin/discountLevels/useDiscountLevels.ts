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
import type { HistoryEntry, Stamp } from "../../../components/HistoryList";

type Dto = components["schemas"]["DiscountLevelResponse"];

/** What the form submits: the name as typed and the percentage as a number. */
export interface DiscountLevelInput {
  name: string;
  percent: number;
}

/** A discount level as the list and the details page show it. */
export interface DiscountLevelItem {
  id: string;
  name: string;
  percent: number;
  isDefault: boolean;
  customerCount: number;
}

export interface DiscountLevelDetails {
  level: DiscountLevelItem;
  /** The ETag header of the read (sent back as If-Match). */
  etag: string;
  created: Stamp;
  changed: Stamp;
}

export type DiscountLevelsState =
  | { status: "loading" }
  | { status: "ready"; levels: DiscountLevelItem[] }
  | { status: "error"; network: boolean; traceId?: string };

/**
 * Outcome of a save. `invalid` carries the server's field errors (field name to codes; a duplicate name is
 * `name: ["duplicate"]`); `conflict` is 412 (changed since it was read); `gone` is 404.
 */
export type SubmitResult =
  | { kind: "saved" }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "conflict" }
  | { kind: "gone" }
  | { kind: "failed" };

/** Outcome of a delete: `inUse` (409 `discountLevelInUse`) carries how many customers use the level. */
export type DeleteResult =
  { kind: "saved" | "conflict" | "gone" | "failed" } | { kind: "inUse"; count: number };

export type DefaultResult = { kind: "saved" | "conflict" | "gone" | "failed" };

export type CreateResult = SubmitResult & { level?: DiscountLevelItem };

function toItem(dto: Dto): DiscountLevelItem {
  return {
    id: dto.id,
    name: dto.name,
    percent: Number(dto.percent),
    isDefault: dto.isDefault,
    customerCount: Number(dto.customerCount),
  };
}

type ApiClient = ReturnType<typeof createApiClient>;

const pathOf = (id: string) => `/api/discount-levels/${encodeURIComponent(id)}`;

/** Reads one level with its ETag header and change stamps. Rejects (NotFoundError on 404). */
async function readLevel(api: ApiClient, id: string): Promise<DiscountLevelDetails> {
  const { data, etag } = await api.send<Dto>("GET", pathOf(id));
  if (!data || etag === null) {
    throw new ApiError(500);
  }
  const stamp = (s: components["schemas"]["ChangeStamp"]): Stamp => ({
    at: s.at,
    by: s.by ?? undefined,
  });
  return {
    level: toItem(data),
    etag,
    created: stamp(data.created),
    changed: stamp(data.changed),
  };
}

/** Saves name and percentage with If-Match. 412 -> "conflict", 404 -> "gone", 400 -> "invalid". */
async function writeLevel(
  api: ApiClient,
  id: string,
  input: DiscountLevelInput,
  etag: string,
): Promise<SubmitResult> {
  try {
    await api.send<Dto>("PUT", pathOf(id), { body: input, etag });
    return { kind: "saved" };
  } catch (error) {
    if (error instanceof ValidationError) return { kind: "invalid", errors: error.errors };
    if (error instanceof PreconditionFailedError) return { kind: "conflict" };
    if (error instanceof NotFoundError) return { kind: "gone" };
    return { kind: "failed" };
  }
}

/** Sets or clears the default mark with If-Match. 412 -> "conflict", 404 -> "gone". */
async function writeDefault(
  api: ApiClient,
  id: string,
  isDefault: boolean,
  etag: string,
): Promise<DefaultResult> {
  try {
    await api.send<Dto>("PUT", `${pathOf(id)}/default`, { body: { isDefault }, etag });
    return { kind: "saved" };
  } catch (error) {
    if (error instanceof PreconditionFailedError) return { kind: "conflict" };
    if (error instanceof NotFoundError) return { kind: "gone" };
    return { kind: "failed" };
  }
}

/** DELETE with If-Match. 409 `discountLevelInUse` carries the customer count. */
async function deleteLevel(api: ApiClient, id: string, etag: string): Promise<DeleteResult> {
  try {
    await api.send<void>("DELETE", pathOf(id), { etag });
    return { kind: "saved" };
  } catch (error) {
    if (error instanceof PreconditionFailedError) return { kind: "conflict" };
    if (error instanceof NotFoundError) return { kind: "gone" };
    if (error instanceof ConflictError && error.code === "discountLevelInUse") {
      return { kind: "inUse", count: error.count ?? 0 };
    }
    return { kind: "failed" };
  }
}

/** Single-level reads and writes for the details page (does not load the list). */
export function useDiscountLevelApi() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const get = useCallback((id: string) => readLevel(api, id), [api]);
  const update = useCallback(
    (id: string, input: DiscountLevelInput, etag: string) => writeLevel(api, id, input, etag),
    [api],
  );
  const setDefault = useCallback(
    (id: string, isDefault: boolean, etag: string) => writeDefault(api, id, isDefault, etag),
    [api],
  );
  const remove = useCallback((id: string, etag: string) => deleteLevel(api, id, etag), [api]);
  const getHistory = useCallback(
    (id: string) => api.getJson<HistoryEntry[]>(`${pathOf(id)}/history`),
    [api],
  );
  return { get, update, setDefault, remove, getHistory };
}

/** Loads the level list and creates levels; the list is refreshed after a create. */
export function useDiscountLevels() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<DiscountLevelsState>({ status: "loading" });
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
        const levels = (await api.getJson<Dto[]>("/api/discount-levels")).map(toItem);
        if (active.current) {
          setState({ status: "ready", levels });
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
    async (input: DiscountLevelInput): Promise<CreateResult> => {
      try {
        const { data } = await api.send<Dto>("POST", "/api/discount-levels", { body: input });
        await fetchList(false);
        return { kind: "saved", level: data ? toItem(data) : undefined };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        return { kind: "failed" };
      }
    },
    [api, fetchList],
  );

  return { state, reload, create };
}
