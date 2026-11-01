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
import type { VendorListItem } from "./VendorList";
import type { SubmitResult, VendorInput } from "./VendorFormDialog";
import type { HistoryEntry, Stamp } from "../../../components/HistoryList";

type VendorDto = components["schemas"]["Vendor"];

export type VendorsState =
  | { status: "loading" }
  | { status: "ready"; vendors: VendorListItem[] }
  | { status: "error"; network: boolean; traceId?: string };

export type UpdateResult = SubmitResult | { kind: "conflict" } | { kind: "gone" };

export type ActiveResult = { kind: "saved" | "conflict" | "gone" | "failed" };

/** Outcome of a delete: `hasArticles` and `hasStockMovements` (409) carry how many articles or deliveries still reference the vendor. */
export type DeleteResult =
  | ActiveResult
  | { kind: "hasArticles"; count: number }
  | { kind: "hasStockMovements"; count: number };

export interface VendorDetails {
  vendor: VendorListItem;
  etag: string;
  created: Stamp;
  lastChanged: Stamp;
}

export type CreateResult = SubmitResult & { vendor?: VendorListItem };

function toItem(vendor: VendorDto): VendorListItem {
  return {
    ...vendor,
    calculationFactor: Number(vendor.calculationFactor),
    activeArticleCount: Number(vendor.activeArticleCount),
  };
}

type ApiClient = ReturnType<typeof createApiClient>;

/** Reads one vendor with its ETag and change stamps. Rejects (NotFoundError on 404). */
async function readVendor(api: ApiClient, id: string): Promise<VendorDetails> {
  const dto = await api.getJson<components["schemas"]["VendorDetails"]>(
    `/api/vendors/${encodeURIComponent(id)}`,
  );
  const stamp = (s: components["schemas"]["ChangeStamp"]): Stamp => ({
    at: s.at,
    by: s.by ?? undefined,
  });
  return {
    vendor: toItem(dto),
    etag: dto.etag,
    created: stamp(dto.created),
    lastChanged: stamp(dto.lastChanged),
  };
}

/** Saves with If-Match. 412 -> "conflict", 404 -> "gone". Does not touch any list. */
async function writeVendor(
  api: ApiClient,
  id: string,
  input: VendorInput,
  etag: string,
): Promise<UpdateResult> {
  try {
    await api.send<VendorDto>("PUT", `/api/vendors/${encodeURIComponent(id)}`, {
      body: input,
      etag,
    });
    return { kind: "saved" };
  } catch (error) {
    if (error instanceof ValidationError) {
      return { kind: "invalid", errors: error.errors };
    }
    if (error instanceof PreconditionFailedError) {
      return { kind: "conflict" };
    }
    if (error instanceof NotFoundError) {
      return { kind: "gone" };
    }
    return { kind: "failed" };
  }
}

/** PUT .../active with If-Match. 412 -> "conflict", 404 -> "gone". Does not touch any list. */
async function writeActive(
  api: ApiClient,
  id: string,
  isActive: boolean,
  etag: string,
): Promise<ActiveResult> {
  try {
    await api.send<VendorDto>("PUT", `/api/vendors/${encodeURIComponent(id)}/active`, {
      body: { isActive },
      etag,
    });
    return { kind: "saved" };
  } catch (error) {
    if (error instanceof PreconditionFailedError) return { kind: "conflict" };
    if (error instanceof NotFoundError) return { kind: "gone" };
    return { kind: "failed" };
  }
}

/** DELETE with If-Match. 412 -> "conflict", 404 -> "gone", 409 hasArticles / hasStockMovements. Does not touch any list. */
async function deleteVendor(api: ApiClient, id: string, etag: string): Promise<DeleteResult> {
  try {
    await api.send<void>("DELETE", `/api/vendors/${encodeURIComponent(id)}`, { etag });
    return { kind: "saved" };
  } catch (error) {
    if (error instanceof PreconditionFailedError) return { kind: "conflict" };
    if (error instanceof NotFoundError) return { kind: "gone" };
    if (error instanceof ConflictError && error.code === "hasArticles") {
      return { kind: "hasArticles", count: error.count ?? 0 };
    }
    if (error instanceof ConflictError && error.code === "hasStockMovements") {
      return { kind: "hasStockMovements", count: error.count ?? 0 };
    }
    return { kind: "failed" };
  }
}

function readHistory(api: ApiClient, id: string): Promise<HistoryEntry[]> {
  return api.getJson<HistoryEntry[]>(`/api/vendors/${encodeURIComponent(id)}/history`);
}

/** Single-vendor reads and the edit write for the details page (does not load the list). */
export function useVendorApi() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const get = useCallback((id: string) => readVendor(api, id), [api]);
  const update = useCallback(
    (id: string, input: VendorInput, etag: string) => writeVendor(api, id, input, etag),
    [api],
  );
  const setActive = useCallback(
    (id: string, isActive: boolean, etag: string) => writeActive(api, id, isActive, etag),
    [api],
  );
  const remove = useCallback((id: string, etag: string) => deleteVendor(api, id, etag), [api]);
  const getHistory = useCallback((id: string) => readHistory(api, id), [api]);
  return { get, update, setActive, remove, getHistory };
}

/** Loads the vendor list and writes through the API client; the list is refreshed after every write. */
export function useVendors() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<VendorsState>({ status: "loading" });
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
        const vendors = (await api.getJson<VendorDto[]>("/api/vendors")).map(toItem);
        if (active.current) {
          setState({ status: "ready", vendors });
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
    async (input: VendorInput): Promise<CreateResult> => {
      try {
        const { data } = await api.send<VendorDto>("POST", "/api/vendors", { body: input });
        await fetchList(false);
        return { kind: "saved", vendor: data ? toItem(data) : undefined };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        return { kind: "failed" };
      }
    },
    [api, fetchList],
  );

  const get = useCallback((id: string) => readVendor(api, id), [api]);

  /** Saves with If-Match. 412 -> "conflict" (caller re-reads), 404 -> "gone" (list is refreshed). */
  const update = useCallback(
    async (id: string, input: VendorInput, etag: string): Promise<UpdateResult> => {
      const result = await writeVendor(api, id, input, etag);
      if (result.kind === "saved" || result.kind === "gone") {
        await fetchList(false);
      }
      return result;
    },
    [api, fetchList],
  );

  /** Sets the active flag with If-Match. Every outcome except "failed" refreshes the list. */
  const setActive = useCallback(
    async (id: string, isActive: boolean, etag: string): Promise<ActiveResult> => {
      const result = await writeActive(api, id, isActive, etag);
      if (result.kind !== "failed") {
        await fetchList(false);
      }
      return result;
    },
    [api, fetchList],
  );

  /** Deletes with If-Match. Every outcome except "failed" refreshes the list. */
  const remove = useCallback(
    async (id: string, etag: string): Promise<DeleteResult> => {
      const result = await deleteVendor(api, id, etag);
      if (result.kind !== "failed") {
        await fetchList(false);
      }
      return result;
    },
    [api, fetchList],
  );

  return { state, reload, create, get, update, setActive, remove };
}
