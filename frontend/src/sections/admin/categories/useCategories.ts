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
import type { CategoryListItem } from "./buildTree";
import type { AccountOption, CategorySubmitResult, EditableCategory } from "./CategoryFormDialog";

export type CategoriesState =
  | { status: "loading" }
  | { status: "ready"; categories: CategoryListItem[] }
  | { status: "error"; network: boolean; traceId?: string };

/**
 * Outcome of a delete: `inUse` carries how many subcategories the category still has, `hasArticles`
 * how many articles reference it.
 */
export type WriteResult =
  | { kind: "saved" | "conflict" | "gone" | "failed" }
  | { kind: "inUse"; count: number }
  | { kind: "hasArticles"; count: number };

/** Outcome of a status change: `changed` lists every category the request changed (target first). */
export type StatusResult =
  | { kind: "saved"; changed: { id: string; displayName: string; isActive: boolean }[] }
  | { kind: "blocked"; blockedBy: { type: string; id: string; label: string } }
  | { kind: "conflict" | "gone" | "failed" };

export interface CategoryCreateInput {
  name: string;
  proceedsAccountId: string;
  parentId?: string;
  noCustomerDiscount: boolean;
}

/** Asset accounts (2000 to 2999) are never offered for categories (filter by `kind`). */
type AccountDto = components["schemas"]["AccountRef"];

type CategoryDto = CategoryListItem & {
  parent?: { id: string; displayName: string; isActive: boolean } | null;
  noCustomerDiscount: boolean;
};

function toItem(category: CategoryListItem): CategoryListItem {
  return {
    ...category,
    subcategoryCount: Number(category.subcategoryCount),
    activeArticleCount: Number(category.activeArticleCount),
    proceedsAccount: {
      ...category.proceedsAccount,
      accountNumber: Number(category.proceedsAccount.accountNumber),
    },
  };
}

/** Loads the category list and writes through the API client; the list is refreshed after every write. */
export function useCategories() {
  const { client, account, scopes, onSessionExpired } = useAuth();
  const api = useMemo(
    () => createApiClient({ auth: client, account, scopes, onSessionExpired }),
    [client, account, scopes, onSessionExpired],
  );
  const [state, setState] = useState<CategoriesState>({ status: "loading" });
  /** `null` until the accounts are known; `false` disables adding (no active account to choose). */
  const [hasActiveAccount, setHasActiveAccount] = useState<boolean | null>(null);
  const active = useRef(true);

  useEffect(() => {
    active.current = true;
    return () => {
      active.current = false;
    };
  }, []);

  /** The active proceeds accounts by number; also keeps `hasActiveAccount` current. */
  const loadAccounts = useCallback(async (): Promise<AccountOption[]> => {
    const accounts = (await api.getJson<AccountDto[]>("/api/proceeds-accounts"))
      .filter((a) => a.isActive && a.kind === "proceeds")
      .map((a) => ({ id: a.id, accountNumber: Number(a.accountNumber), name: a.name }))
      .sort((a, b) => a.accountNumber - b.accountNumber);
    if (active.current) {
      setHasActiveAccount(accounts.length > 0);
    }
    return accounts;
  }, [api]);

  /** Fetches the list. A failed refresh while a list is shown keeps that list. */
  const fetchList = useCallback(
    async (showLoading: boolean) => {
      if (showLoading) {
        setState({ status: "loading" });
      }
      try {
        const categories = (await api.getJson<CategoryListItem[]>("/api/categories")).map(toItem);
        if (active.current) {
          setState({ status: "ready", categories });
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
    // A failure here leaves the add button enabled; the server checks the account anyway.
    loadAccounts().catch(() => undefined);
  }, [fetchList, loadAccounts]);

  const reload = useCallback(() => fetchList(true), [fetchList]);

  const loadCategory = useCallback(
    async (id: string): Promise<EditableCategory> => {
      const dto = await api.getJson<CategoryDto>(`/api/categories/${encodeURIComponent(id)}`);
      const item = toItem(dto);
      return {
        name: item.name,
        proceedsAccount: item.proceedsAccount,
        parent: dto.parent ?? null,
        noCustomerDiscount: dto.noCustomerDiscount,
        etag: item.etag,
      };
    },
    [api],
  );

  const create = useCallback(
    async (input: CategoryCreateInput): Promise<CategorySubmitResult> => {
      try {
        await api.send<CategoryListItem>("POST", "/api/categories", { body: input });
        await fetchList(false);
        return { kind: "saved" };
      } catch (error) {
        if (error instanceof ValidationError) {
          return { kind: "invalid", errors: error.errors };
        }
        if (error instanceof ConflictError && error.code === "hasArticles") {
          // A subcategory cannot be added beneath a leaf that has articles.
          return { kind: "hasArticles", count: error.count ?? 0 };
        }
        return { kind: "failed" };
      }
    },
    [api, fetchList],
  );

  /** Changes name, account and "Kein Kundenrabatt" with If-Match. 412 -> "conflict" (caller re-reads), 404 -> "gone". */
  const update = useCallback(
    async (
      id: string,
      input: { name: string; proceedsAccountId: string; noCustomerDiscount: boolean },
      etag: string,
    ): Promise<CategorySubmitResult> => {
      try {
        await api.send<CategoryListItem>("PUT", `/api/categories/${encodeURIComponent(id)}`, {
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
          // The family's ETag changed: the list is stale too.
          await fetchList(false);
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
  const remove = useCallback(
    async (id: string, etag: string): Promise<WriteResult> => {
      let result: WriteResult;
      try {
        await api.send<void>("DELETE", `/api/categories/${encodeURIComponent(id)}`, { etag });
        result = { kind: "saved" };
      } catch (error) {
        if (error instanceof PreconditionFailedError) {
          result = { kind: "conflict" };
        } else if (error instanceof NotFoundError) {
          result = { kind: "gone" };
        } else if (error instanceof ConflictError && error.code === "inUse") {
          result = { kind: "inUse", count: error.count ?? 0 };
        } else if (error instanceof ConflictError && error.code === "hasArticles") {
          result = { kind: "hasArticles", count: error.count ?? 0 };
        } else {
          return { kind: "failed" };
        }
      }
      await fetchList(false);
      return result;
    },
    [api, fetchList],
  );

  /** PUT .../active with If-Match. Every outcome except "failed" refreshes the list. */
  const setActive = useCallback(
    async (id: string, isActive: boolean, etag: string): Promise<StatusResult> => {
      let result: StatusResult;
      try {
        const response = await api.send<{
          changed: { id: string; displayName: string; isActive: boolean }[];
        }>("PUT", `/api/categories/${encodeURIComponent(id)}/active`, {
          body: { isActive },
          etag,
        });
        result = { kind: "saved", changed: response.data?.changed ?? [] };
      } catch (error) {
        if (error instanceof PreconditionFailedError) {
          result = { kind: "conflict" };
        } else if (error instanceof NotFoundError) {
          result = { kind: "gone" };
        } else if (
          error instanceof ConflictError &&
          error.code === "reactivationBlocked" &&
          error.blockedBy
        ) {
          result = { kind: "blocked", blockedBy: error.blockedBy };
        } else {
          return { kind: "failed" };
        }
      }
      await fetchList(false);
      return result;
    },
    [api, fetchList],
  );

  return {
    state,
    reload,
    create,
    update,
    setActive,
    remove,
    loadAccounts,
    loadCategory,
    hasActiveAccount,
  };
}
