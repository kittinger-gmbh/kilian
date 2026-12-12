import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError, NetworkError, SessionExpiredError, ValidationError } from "../../api/client";
import { useResourceApi, type ResourceResult } from "../../api/useResourceApi";

/**
 * What differs between admin resources: the base path, the 409 codes shown as their own text (a module constant) and
 * how a list row / the details response is read from the response. Without a mapper the response is used as it is.
 * A config is a module constant.
 */
export interface AdminResourceConfig<
  TItem,
  TDetails = unknown,
  TDto = TItem,
  TDetailsDto = TDetails,
> {
  /** For example "/api/vendors". */
  base: string;
  refusals?: readonly string[];
  toItem?: (dto: TDto) => TItem;
  toDetails?: (dto: TDetailsDto) => TDetails;
}

export type AdminListState<TItem> =
  | { status: "loading" }
  | { status: "ready"; items: TItem[] }
  | { status: "error"; network: boolean; traceId?: string };

export type AdminCreateResult<TItem> =
  | { kind: "saved"; item?: TItem }
  | { kind: "invalid"; errors: Record<string, string[]> }
  | { kind: "failed" };

/**
 * Single-item reads and writes of one resource for details pages (does not load the list): `get` maps the response
 * with `toDetails`, the writes answer with a `ResourceResult` (412 conflict, 404 gone, 409 refused, 400 invalid).
 */
export function useAdminResourceApi<TItem, TDetails, TDto, TDetailsDto>(
  config: AdminResourceConfig<TItem, TDetails, TDto, TDetailsDto>,
) {
  const resource = useResourceApi(config.base, config.refusals);
  const { get: read } = resource;
  const { toDetails } = config;
  const get = useCallback(
    async (id: string): Promise<TDetails> => {
      const dto = await read<TDetailsDto>(id);
      return toDetails ? toDetails(dto) : (dto as unknown as TDetails);
    },
    [read, toDetails],
  );
  return { ...resource, get };
}

/** A write that changed (or found out about a change of) the list refreshes it; a plain failure does not. */
const refreshes = (result: ResourceResult) =>
  result.kind === "saved" ||
  result.kind === "conflict" ||
  result.kind === "gone" ||
  result.kind === "refused";

/**
 * Loads the list of one resource and writes through the API client; the list is refreshed after the writes that
 * changed it. A failed refresh while a list is shown keeps that list.
 */
export function useAdminResource<TItem, TDetails = unknown, TDto = TItem, TDetailsDto = TDetails>(
  config: AdminResourceConfig<TItem, TDetails, TDto, TDetailsDto>,
) {
  const resource = useAdminResourceApi(config);
  const { api, get, history } = resource;
  const { base, toItem } = config;
  const [state, setState] = useState<AdminListState<TItem>>({ status: "loading" });
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);

  const fetchList = useCallback(
    async (showLoading: boolean) => {
      if (showLoading) {
        setState({ status: "loading" });
      }
      try {
        const dtos = await api.getJson<TDto[]>(base);
        const items = toItem ? dtos.map(toItem) : (dtos as unknown as TItem[]);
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
    [api, base, toItem],
  );

  useEffect(() => {
    void fetchList(false);
  }, [fetchList]);

  /** Starts from the loading state. */
  const reload = useCallback(() => fetchList(true), [fetchList]);
  /** Reads the list again and keeps the shown one while that fails. */
  const refresh = useCallback(() => fetchList(false), [fetchList]);

  const create = useCallback(
    async (input: unknown): Promise<AdminCreateResult<TItem>> => {
      try {
        const { data } = await api.send<TDto>("POST", base, { body: input });
        await fetchList(false);
        return {
          kind: "saved",
          item: data ? (toItem ? toItem(data) : (data as unknown as TItem)) : undefined,
        };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        return { kind: "failed" };
      }
    },
    [api, base, fetchList, toItem],
  );

  const { update: writeUpdate, setActive: writeActive, remove: writeRemove } = resource;

  /** Saves with If-Match. 412 -> "conflict" (caller re-reads), 404 -> "gone" (list is refreshed). */
  const update = useCallback(
    async (id: string, input: unknown, etag: string): Promise<ResourceResult> => {
      const result = await writeUpdate(id, input, etag);
      if (result.kind === "saved" || result.kind === "gone") {
        await fetchList(false);
      }
      return result;
    },
    [writeUpdate, fetchList],
  );

  /** Sets the active flag with If-Match. Every outcome except a plain failure refreshes the list. */
  const setActive = useCallback(
    async (id: string, isActive: boolean, etag: string): Promise<ResourceResult> => {
      const result = await writeActive(id, isActive, etag);
      if (refreshes(result)) {
        await fetchList(false);
      }
      return result;
    },
    [writeActive, fetchList],
  );

  /** Deletes with If-Match. Every outcome except a plain failure refreshes the list. */
  const remove = useCallback(
    async (id: string, etag: string): Promise<ResourceResult> => {
      const result = await writeRemove(id, etag);
      if (refreshes(result)) {
        await fetchList(false);
      }
      return result;
    },
    [writeRemove, fetchList],
  );

  return { state, reload, refresh, create, get, history, update, setActive, remove, resource };
}
